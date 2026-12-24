using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>Итог проверки XML по XSD комплекта.</summary>
/// <param name="Xml">Собранный XML; <c>null</c>, если собрать не удалось.</param>
/// <param name="Issues">Замечания XSD-валидации.</param>
/// <param name="Error">Почему XML не собрался: комплект не компилировался или пустой.</param>
/// <param name="TimedOut">Схема не уложилась в отведённое время.</param>
public sealed record XmlValidationResult(
    string? Xml,
    IReadOnlyCollection<DocumentCheckIssue> Issues,
    string? Error,
    bool TimedOut = false)
{
    public bool IsBuilt => Xml is not null && Error is null;
}

/// <summary>
/// Сборка XML по документу и проверка его по XSD из комплекта версии схемы.
/// </summary>
/// <remarks>
/// Набор схем берётся из <see cref="SchemaSetCache"/>: компиляция 587 КБ XSD
/// занимает секунды, а проверок на документ — десятки. Сама валидация ограничена
/// по времени (<see cref="Timeout"/>): зависший разбор не должен держать запрос.
/// </remarks>
public sealed class DocumentXmlValidator(SchemaSetCache cache)
{
    /// <summary>Предел времени на XSD-контур: дольше — замечание <c>xsd_timeout</c>.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly SchemaSetCache _cache = cache;

    /// <summary>Собирает XML и проверяет его по комплекту схемы версии.</summary>
    public XmlValidationResult Validate(string? dataJson, SchemaVersion? schema, ObjectKind? objectKind = null)
    {
        if (_cache.Get(schema) is not { } compiled)
            return new XmlValidationResult(
                null,
                [],
                schema is null
                    ? "У документа нет версии схемы."
                    : $"Комплект схемы {schema.Code} не загружен: проверка по XSD невозможна.");

        XDocument document;

        try
        {
            // [fix(form-validation)] Передаём compiled (для сортировки по xs:sequence) и objectKind (для xs:choice ObjectDescription).
            document = DocumentXmlBuilder.Build(dataJson, schema!, compiled, objectKind);
        }
        catch (ArgumentException exception)
        {
            return new XmlValidationResult(null, [], $"XML не собирается по каталогу полей: {exception.Message}");
        }

        var issues = new ConcurrentBag<DocumentCheckIssue>();
        var code = schema!.Code;

        var task = Task.Run(() =>
        {
            try
            {
                // [fix(backend-ci)] XDocument.Validate передаёт проблемный XElement/XAttribute в sender,
                // тогда как args.Exception.SourceObject при проверке текста элемента часто бывает null.
                document.Validate(compiled.Set, (sender, args) =>
                {
                    var path = PathOf(sender, args.Exception);

                    var code = CodeOf(args.Exception, args.Message);
                    var field = FieldForPath(schema!.Fields, path);
                    issues.Add(Error(
                        code,
                        FriendlyMessage(code, field),
                        path,
                        ExpectedOf(sender, args.Exception),
                        ActualOf(sender, args.Exception),
                        field));
                });
            }
            catch (XmlSchemaValidationException exception)
            {
                issues.Add(Error(
                    DocumentIssueCodes.XsdType,
                    exception.Message,
                    PathOf(exception),
                    expected: null,
                    actual: null));
            }
        });

        if (!task.Wait(Timeout))
        {
            // Задача не отменяется: XmlSchemaSet не умеет прерываться. Её результат
            // просто не нужен — ответ считается по таймауту.
            return new XmlValidationResult(
                DocumentXmlBuilder.Format(document),
                [
                    Error(
                        DocumentIssueCodes.XsdTimeout,
                        $"Проверка по схеме {code} не уложилась в {Timeout.TotalSeconds:0} с.",
                        path: null,
                        expected: null,
                        actual: null),
                ],
                Error: null,
                TimedOut: true);
        }

        return new XmlValidationResult(
            DocumentXmlBuilder.Format(document),
            issues.OrderBy(issue => issue.XmlPath, StringComparer.Ordinal).ToArray(),
            null);
    }

    private static DocumentCheckIssue Error(
        string code,
        string message,
        string? path,
        string? expected,
        string? actual,
        SchemaField? definition = null) =>
        new(
            DocumentIssueSeverity.Error,
            code,
            Build(message, expected, actual),
            section: definition is null ? null : DocumentSections.ParseCode(definition.Section),
            field: definition?.FieldId,
            DocumentContour.Xsd,
            definition?.XmlPath ?? path,
            sectionCode: definition?.Section);

    /// <summary>Сообщение с ожидаемым и фактическим значением: эксперту нужны оба.</summary>
    private static string Build(string message, string? expected, string? actual)
    {
        var text = message;

        if (expected is { Length: > 0 })
            text += $" Ожидается: {expected}.";

        if (actual is { Length: > 0 })
            text += $" Получено: {actual}.";

        return text.Length <= 500 ? text : text[..500];
    }

    /// <summary>Адрес ошибки в XML: по нему фронт делает «Перейти».</summary>
    private static string? PathOf(XmlSchemaException? exception) => PathOf(null, exception);

    private static string? PathOf(object? sender, XmlSchemaException? exception)
    {
        var source = sender ?? (exception as XmlSchemaValidationException)?.SourceObject;
        if (source is XAttribute attribute && attribute.Parent is { } owner)
            return $"{XPath(owner)}/@{attribute.Name.LocalName}";

        return ElementOf(sender, exception) is { } element
            ? XPath(element)
            : null;
    }

    private static XElement? ElementOf(object? sender, XmlSchemaException? exception) =>
        (sender ?? (exception as XmlSchemaValidationException)?.SourceObject) switch
        {
            XElement element => element,
            XNode node => node.Parent,
            XAttribute attribute => attribute.Parent,
            _ => null,
        };

    private static string XPath(XElement element)
    {
        var segments = new Stack<string>();

        for (var current = element; current is not null; current = current.Parent)
        {
            var index = current.Parent is null
                ? 1
                : current.Parent.Elements(current.Name).TakeWhile(sibling => sibling != current).Count() + 1;

            segments.Push($"/{current.Name.LocalName}[{index}]");
        }

        return string.Concat(segments);
    }

    private static string FriendlyMessage(string code, SchemaField? field)
    {
        var subject = field is null ? "Документ" : $"Поле «{field.Label}»";
        return code switch
        {
            var value when value == DocumentIssueCodes.XsdUnexpected => $"{subject}: XML содержит элемент, которого нет в схеме.",
            var value when value == DocumentIssueCodes.XsdIncomplete => $"{subject}: отсутствует обязательный элемент.",
            var value when value == DocumentIssueCodes.XsdPattern => $"{subject}: значение не соответствует формату, заданному схемой.",
            var value when value == DocumentIssueCodes.XsdEnum => $"{subject}: значение отсутствует в допустимом перечне схемы.",
            var value when value == DocumentIssueCodes.XsdOrder => $"{subject}: нарушен порядок элементов, заданный схемой.",
            _ => $"{subject}: значение не соответствует типу данных, заданному схемой.",
        };
    }

    private static SchemaField? FieldForPath(IReadOnlyCollection<SchemaField> fields, string? xmlPath)
    {
        if (string.IsNullOrWhiteSpace(xmlPath)) return null;
        static string Normalize(string path) => "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => segment.Contains('[') ? segment[..segment.IndexOf('[')] : segment));
        var normalized = Normalize(xmlPath);
        var exact = fields.FirstOrDefault(field => field.XmlPath is { Length: > 0 } path
            && string.Equals(Normalize(path), normalized, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var parents = fields.Where(field => field.XmlPath is { Length: > 0 } path
                && Normalize(path).StartsWith(normalized + "/", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return parents.Length == 1 ? parents[0] : null;
    }

    /// <summary>Код замечания по виду ошибки схемы: от него зависит подсветка.</summary>
    private static string CodeOf(XmlSchemaException? exception, string message)
    {
        var text = $"{message} {exception?.Message}";

        if (text.Contains("has invalid child element", StringComparison.OrdinalIgnoreCase)
            || text.Contains("unexpected", StringComparison.OrdinalIgnoreCase)
            || text.Contains("недопустимый дочерний", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdUnexpected;

        if (text.Contains("missing", StringComparison.OrdinalIgnoreCase)
            || text.Contains("required", StringComparison.OrdinalIgnoreCase)
            || text.Contains("отсутствует", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdIncomplete;

        if (text.Contains("pattern", StringComparison.OrdinalIgnoreCase)
            || text.Contains("шаблон", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdPattern;

        if (text.Contains("enumeration", StringComparison.OrdinalIgnoreCase)
            || text.Contains("перечислен", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdEnum;

        if (text.Contains("order", StringComparison.OrdinalIgnoreCase)
            || text.Contains("sequence", StringComparison.OrdinalIgnoreCase)
            || text.Contains("порядок", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdOrder;

        return DocumentIssueCodes.XsdType;
    }

    /// <summary>Что ожидалось: имя элемента, на котором споткнулся валидатор.</summary>
    private static string? ExpectedOf(object? sender, XmlSchemaException? exception) =>
        ElementOf(sender, exception) is { } element
            && element.Value.Length > 0
                ? Truncate(element.Name.LocalName)
                : null;

    /// <summary>Что пришло: значение элемента.</summary>
    private static string? ActualOf(object? sender, XmlSchemaException? exception) =>
        ElementOf(sender, exception) is { } element
            && element.Value.Length > 0
                ? Truncate(element.Value)
                : null;

    private static string Truncate(string value) => value.Length <= 80 ? value : value[..80] + "…";
}
