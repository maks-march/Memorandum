using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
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
public sealed partial class DocumentXmlValidator(SchemaSetCache cache)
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
                // [fix(versions-schema-xsd)] Извлекаем информативную русскую причину из XSD-валидатора
                // и определяем раздел/узел даже для составных блоков (например /Construction/DesignerNote).
                document.Validate(compiled.Set, (sender, args) =>
                {
                    var path = PathOf(sender, args.Exception);
                    var rawMessage = args.Message ?? args.Exception?.Message ?? string.Empty;
                    var issueCode = CodeOf(args.Exception, rawMessage);
                    // [fix(audit-2026-12-26)] При ошибке «element 'Parent' has invalid child element 'Child'»
                    // .NET XDocument.Validate передаёт в sender дочерний узел Child, а не контейнер Parent.
                    // Поднимаемся к родителю Parent, чтобы верно перевести ожидаемые элементы в его контексте
                    // и при единственном пропущенном обязательном элементе сразу направить «Перейти» на него.
                    var effectivePath = AdjustPathForInvalidChild(path, issueCode, rawMessage);
                    var target = ResolveTarget(schema!.Fields, effectivePath, rawMessage);
                    var jumpTarget = ResolveExpectedJumpTarget(schema.Fields, effectivePath, issueCode, rawMessage) ?? target;
                    var actual = ActualOf(sender, args.Exception);
                    var message = BuildHumanMessage(
                        issueCode,
                        target,
                        schema.Fields,
                        actual,
                        rawMessage);

                    issues.Add(Error(
                        issueCode,
                        message,
                        jumpTarget.XmlPath ?? target.XmlPath ?? path,
                        jumpTarget.Field ?? target.Field,
                        jumpTarget.SectionCode ?? target.SectionCode));
                });
            }
            catch (XmlSchemaValidationException exception)
            {
                issues.Add(Error(
                    DocumentIssueCodes.XsdType,
                    exception.Message,
                    PathOf(exception),
                    definition: null,
                    fallbackSectionCode: null));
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
                        definition: null,
                        fallbackSectionCode: null),
                ],
                Error: null,
                TimedOut: true);
        }

        return new XmlValidationResult(
            DocumentXmlBuilder.Format(document),
            issues.OrderBy(issue => issue.XmlPath, StringComparer.Ordinal).ToArray(),
            null);
    }

    private sealed record ResolvedTarget(
        SchemaField? Field,
        string? SectionCode,
        string? XmlPath,
        string? NormalizedPath,
        string? ElementName);

    private static DocumentCheckIssue Error(
        string code,
        string message,
        string? path,
        SchemaField? definition,
        string? fallbackSectionCode)
    {
        var sectionCode = definition?.Section ?? fallbackSectionCode;
        var truncated = message.Length <= 500 ? message : message[..499] + "…";
        // [fix(audit-2026-12-26-v2)] Сохраняем XPath с индексом элемента [2]+ для повторяющихся блоков (MainTEI[2] и т.д.),
        // чтобы «Перейти» в редакторе фокусировал точную строку массива.
        var xmlPath = HasNonFirstIndex(path) ? path : (definition?.XmlPath ?? path);
        return new DocumentCheckIssue(
            DocumentIssueSeverity.Error,
            code,
            truncated,
            section: sectionCode is null ? null : DocumentSections.ParseCode(sectionCode),
            field: definition?.FieldId,
            DocumentContour.Xsd,
            xmlPath,
            sectionCode: sectionCode);
    }

    private static bool HasNonFirstIndex(string? path) =>
        path is { Length: > 0 } && NonFirstIndexRegex().IsMatch(path);

    [GeneratedRegex(@"\[(?:[2-9]|\d{2,})\]")]
    private static partial Regex NonFirstIndexRegex();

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

    private static string? AdjustPathForInvalidChild(string? xmlPath, string issueCode, string rawMessage)
    {
        if (string.IsNullOrWhiteSpace(xmlPath) || issueCode != DocumentIssueCodes.XsdUnexpected)
            return xmlPath;

        var invalidChild = ExtractInvalidChildElement(rawMessage);
        if (string.IsNullOrWhiteSpace(invalidChild))
            return xmlPath;

        var segments = xmlPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
            return xmlPath;

        var lastRaw = segments[^1];
        var lastName = lastRaw.Contains('[') ? lastRaw[..lastRaw.IndexOf('[')] : lastRaw;
        if (!string.Equals(lastName, invalidChild, StringComparison.OrdinalIgnoreCase))
            return xmlPath;

        return "/" + string.Join('/', segments[..^1]);
    }

    private static ResolvedTarget? ResolveExpectedJumpTarget(
        IReadOnlyCollection<SchemaField> fields,
        string? parentPath,
        string issueCode,
        string rawMessage)
    {
        if (string.IsNullOrWhiteSpace(parentPath)
            || (issueCode != DocumentIssueCodes.XsdUnexpected && issueCode != DocumentIssueCodes.XsdIncomplete))
            return null;

        var expected = ExtractExpectedElements(rawMessage);
        if (expected.Length != 1)
            return null;

        var candidatePath = $"{NormalizePath(parentPath)}/{expected[0]}";
        var resolved = ResolveTarget(fields, candidatePath, string.Empty);
        return resolved.SectionCode is not null ? resolved : null;
    }

    private static string NormalizePath(string path) =>
        "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => segment.Contains('[') ? segment[..segment.IndexOf('[')] : segment));

    /// <summary>
    /// [fix(versions-schema-xsd)] Сопоставляет XPath ошибки с полем или составным блоком каталога,
    /// всегда определяя SectionCode (чтобы кнопка «Перейти» и колонка «Раздел» работали для любых узлов).
    /// </summary>
    private static ResolvedTarget ResolveTarget(
        IReadOnlyCollection<SchemaField> fields,
        string? xmlPath,
        string rawMessage)
    {
        if (string.IsNullOrWhiteSpace(xmlPath))
            return new ResolvedTarget(null, null, null, null, null);

        var normalized = NormalizePath(xmlPath);
        var lastSegment = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

        // 1. Точное совпадение с листовым полем или атрибутом.
        var exact = fields.FirstOrDefault(field => field.XmlPath is { Length: > 0 } path
            && string.Equals(NormalizePath(path), normalized, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return new ResolvedTarget(exact, exact.Section, exact.XmlPath, normalized, lastSegment);

        // 2. Смешанное текстовое содержимое элемента (например .../Text -> .../Text/#text).
        var mixedText = fields.FirstOrDefault(field => field.XmlPath is { Length: > 0 } path
            && string.Equals(NormalizePath(path), normalized + "/#text", StringComparison.OrdinalIgnoreCase));
        if (mixedText is not null && !rawMessage.Contains("incomplete content", StringComparison.OrdinalIgnoreCase)
            && !rawMessage.Contains("invalid child element", StringComparison.OrdinalIgnoreCase))
            return new ResolvedTarget(mixedText, mixedText.Section, mixedText.XmlPath, normalized, lastSegment);

        // 3. Отсутствующий обязательный атрибут у элемента.
        var missingAttr = ExtractMissingAttribute(rawMessage);
        if (missingAttr is { Length: > 0 })
        {
            var attrField = fields.FirstOrDefault(field => field.XmlPath is { Length: > 0 } path
                && string.Equals(NormalizePath(path), $"{normalized}/@{missingAttr}", StringComparison.OrdinalIgnoreCase));
            if (attrField is not null)
                return new ResolvedTarget(attrField, attrField.Section, attrField.XmlPath, $"{normalized}/@{missingAttr}", $"@{missingAttr}");
        }

        // 4. Составной контейнер (например /Construction/DesignerNote): находим раздел и дочерние поля.
        var descendants = fields.Where(field => field.XmlPath is { Length: > 0 } path
                && NormalizePath(path).StartsWith(normalized + "/", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (descendants.Length == 1)
            return new ResolvedTarget(descendants[0], descendants[0].Section, descendants[0].XmlPath, normalized, lastSegment);

        if (descendants.Length > 1)
            return new ResolvedTarget(null, descendants[0].Section, normalized, normalized, lastSegment);

        // 5. Фолбэк: поднимаемся к предку, чтобы определить хотя бы раздел.
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var len = segments.Length - 1; len >= 1; len--)
        {
            var ancestorPrefix = "/" + string.Join('/', segments[..len]) + "/";
            var match = fields.FirstOrDefault(field => field.XmlPath is { Length: > 0 } path
                && NormalizePath(path).StartsWith(ancestorPrefix, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return new ResolvedTarget(null, match.Section, normalized, normalized, lastSegment);
        }

        return new ResolvedTarget(null, null, normalized, normalized, lastSegment);
    }

    private static string BuildHumanMessage(
        string code,
        ResolvedTarget target,
        IReadOnlyCollection<SchemaField> allFields,
        string? actual,
        string rawMessage)
    {
        var subject = target.Field is not null
            ? $"Поле «{target.Field.Label}»"
            : target.ElementName is { Length: > 0 } elemName
                ? $"Блок «{DescribeContainer(elemName)}» ({elemName})"
                : "Документ";

        var expectedElements = ExtractExpectedElements(rawMessage);
        var expectedFormatted = expectedElements.Length > 0
            ? string.Join(", ", expectedElements.Select(tag => DescribeElement(target.NormalizedPath, tag, allFields)))
            : null;

        var unexpectedElem = ExtractInvalidChildElement(rawMessage);
        var missingAttr = ExtractMissingAttribute(rawMessage);

        if (missingAttr is { Length: > 0 })
        {
            var attrDesc = DescribeElement(target.NormalizedPath, "@" + missingAttr, allFields);
            return $"{subject}: отсутствует обязательный атрибут {attrDesc}.";
        }

        if (code == DocumentIssueCodes.XsdIncomplete)
        {
            if (expectedFormatted is { Length: > 0 })
                return $"{subject}: блок заполнен не полностью — добавьте хотя бы один из элементов: {expectedFormatted} (или очистите блок).";

            return $"{subject}: отсутствует обязательный вложенный элемент.";
        }

        if (code == DocumentIssueCodes.XsdUnexpected)
        {
            var unexpectedDesc = unexpectedElem is { Length: > 0 }
                ? DescribeElement(target.NormalizedPath, unexpectedElem, allFields)
                : null;
            if (expectedFormatted is { Length: > 0 } && unexpectedDesc is not null)
                return $"{subject}: перед элементом {unexpectedDesc} ожидается {expectedFormatted}.";
            var msg = unexpectedDesc is not null
                ? $"{subject}: недопустимый элемент {unexpectedDesc}."
                : $"{subject}: содержит элемент, которого нет в схеме.";
            if (expectedFormatted is { Length: > 0 })
                msg += $" Ожидается: {expectedFormatted}.";
            return msg;
        }

        if (code == DocumentIssueCodes.XsdOrder)
        {
            var msg = $"{subject}: нарушен порядок элементов, заданный схемой.";
            if (expectedFormatted is { Length: > 0 })
                msg += $" Ожидается: {expectedFormatted}.";
            return msg;
        }

        if (code == DocumentIssueCodes.XsdPattern)
        {
            var msg = $"{subject}: значение не соответствует формату, заданному схемой.";
            if (actual is { Length: > 0 })
                msg += $" Получено: «{actual}».";
            if (target.Field?.Hint is { Length: > 0 } hint)
                msg += $" Подсказка: {Truncate(hint)}.";
            return msg;
        }

        if (code == DocumentIssueCodes.XsdEnum)
        {
            var msg = $"{subject}: значение отсутствует в допустимом перечне схемы.";
            if (actual is { Length: > 0 })
                msg += $" Получено: «{actual}».";
            return msg;
        }

        // XsdType и прочие ошибки ограничений типов XSD
        var typeDetail = DescribeTypeFailure(rawMessage);
        var result = $"{subject}: {typeDetail}";
        if (actual is { Length: > 0 })
            result += $" Получено: «{actual}».";
        if (expectedFormatted is { Length: > 0 })
            result += $" Ожидается: {expectedFormatted}.";
        return result;
    }

    private static string DescribeTypeFailure(string rawMessage)
    {
        if (rawMessage.Contains("MaxLength", StringComparison.OrdinalIgnoreCase))
            return "превышена максимальная длина значения, заданная схемой.";
        if (rawMessage.Contains("MinLength", StringComparison.OrdinalIgnoreCase))
            return "значение короче минимальной длины, заданной схемой.";
        if (rawMessage.Contains("MinInclusive", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("MaxInclusive", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("MinExclusive", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("MaxExclusive", StringComparison.OrdinalIgnoreCase))
            return "числовое значение выходит за допустимый диапазон, заданный схемой.";
        if (rawMessage.Contains("DateTime", StringComparison.OrdinalIgnoreCase))
            return "не соответствует формату даты и времени, заданному схемой (ожидается ГГГГ-ММ-ДДTЧЧ:ММ:СС).";
        if (rawMessage.Contains("Date", StringComparison.OrdinalIgnoreCase)
            && rawMessage.Contains("datatype", StringComparison.OrdinalIgnoreCase))
            return "не соответствует формату даты, заданному схемой (ожидается ГГГГ-ММ-ДД).";
        if (rawMessage.Contains("Decimal", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("Integer", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("Int32", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("Int64", StringComparison.OrdinalIgnoreCase))
            return "ожидается корректное числовое значение, заданное схемой.";
        if (rawMessage.Contains("cannot contain text", StringComparison.OrdinalIgnoreCase))
            return "блок не может содержать произвольный текст напрямую — заполните вложенные элементы, заданные схемой.";

        return "значение не соответствует типу данных, заданному схемой.";
    }

    private static string DescribeElement(
        string? parentNormalizedPath,
        string elementName,
        IReadOnlyCollection<SchemaField> allFields)
    {
        if (parentNormalizedPath is { Length: > 0 })
        {
            var directPath = $"{parentNormalizedPath}/{elementName}";
            var exact = allFields.FirstOrDefault(f => f.XmlPath is { Length: > 0 } xp
                && (string.Equals(NormalizePath(xp), directPath, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(NormalizePath(xp), directPath + "/#text", StringComparison.OrdinalIgnoreCase)));
            if (exact is not null)
                return $"«{exact.Label}» ({elementName})";

            var nested = allFields.FirstOrDefault(f => f.XmlPath is { Length: > 0 } xp
                && NormalizePath(xp).StartsWith(directPath + "/", StringComparison.OrdinalIgnoreCase));
            if (nested is not null)
            {
                var known = DescribeContainer(elementName.TrimStart('@'));
                return !string.Equals(known, elementName, StringComparison.OrdinalIgnoreCase)
                    ? $"«{known}» ({elementName})"
                    : $"«{nested.Label}» ({elementName})";
            }
        }

        var clean = elementName.TrimStart('@');
        var mapped = DescribeContainer(clean);
        return !string.Equals(mapped, clean, StringComparison.OrdinalIgnoreCase)
            ? $"«{mapped}» ({elementName})"
            : $"«{elementName}»";
    }

    private static string DescribeContainer(string segment) =>
        segment.ToLowerInvariant() switch
        {
            "designernote" => "Примечание разработчика",
            "subtitle" => "Подзаголовок",
            "text" => "Произвольное текстовое описание",
            "table" => "Произвольная таблица",
            "titlerow" => "Строка заголовка таблицы",
            "row" => "Строка таблицы",
            "cell" => "Ячейка таблицы",
            "title" => "Наименование блока",
            "meta" => "Метаданные",
            "file" => "Файл",
            "objectdescription" => "Описание объекта",
            "nonindustrialobject" => "Непроизводственный объект",
            "industrialobject" => "Производственный объект",
            "linearobject" => "Линейный объект",
            "objectparts" => "Части объекта",
            "objectpart" => "Часть объекта",
            "address" => "Адрес",
            "coordinates" => "Координаты",
            "pricezone" => "Ценовая зона",
            "maintei" => "Основные ТЭП",
            "additionaltei" => "Дополнительные ТЭП",
            "resources" => "Ресурсы",
            "resource" => "Ресурс",
            "constructiondates" => "Сроки строительства",
            "projectdocumentationcontent" => "Состав проектной документации",
            "explanatorynoteestimate" => "Пояснительная записка к смете",
            "signatures" => "Подписи",
            "financesources" => "Источники финансирования",
            "financesource" => "Источник финансирования",
            _ => segment,
        };

    private static string[] ExtractExpectedElements(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return [];

        var match = ExpectedElementsRegex().Match(message);
        if (!match.Success)
            return [];

        var raw = match.Groups[1].Value;
        return raw
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token =>
            {
                var cleaned = token.Trim().Trim('\'', '"', '«', '»', '.');
                var colon = cleaned.LastIndexOf(':');
                return colon >= 0 && colon < cleaned.Length - 1 ? cleaned[(colon + 1)..] : cleaned;
            })
            .Where(name => name.Length > 0 && name.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToArray();
    }

    private static string? ExtractInvalidChildElement(string message)
    {
        var match = InvalidChildRegex().Match(message);
        if (!match.Success) return null;
        var raw = match.Groups[1].Value.Trim();
        var colon = raw.LastIndexOf(':');
        return colon >= 0 && colon < raw.Length - 1 ? raw[(colon + 1)..] : raw;
    }

    private static string? ExtractMissingAttribute(string message)
    {
        var match = MissingAttributeRegex().Match(message);
        if (!match.Success) return null;
        var raw = match.Groups[1].Value.Trim();
        var colon = raw.LastIndexOf(':');
        return colon >= 0 && colon < raw.Length - 1 ? raw[(colon + 1)..] : raw;
    }

    [GeneratedRegex(@"(?:expected|ожидаемых элементов):\s*'?([^'\r\n.]+)'?", RegexOptions.IgnoreCase)]
    private static partial Regex ExpectedElementsRegex();

    [GeneratedRegex(@"invalid child element\s+'([^']+)'", RegexOptions.IgnoreCase)]
    private static partial Regex InvalidChildRegex();

    [GeneratedRegex(@"required attribute\s+'([^']+)'", RegexOptions.IgnoreCase)]
    private static partial Regex MissingAttributeRegex();

    /// <summary>Код замечания по виду ошибки схемы: от него зависит подсветка.</summary>
    private static string CodeOf(XmlSchemaException? exception, string message)
    {
        var text = $"{message} {exception?.Message}";

        // [fix(audit-2026-12-26-v2)] Проверяем точные диагностические фразы .NET XSD вместо одиночных слов
        // ("order", "required", "missing"), которые ложно срабатывали на именах элементов вроде <OrderDate> или <RequiredCode>.
        if (text.Contains("has invalid child element", StringComparison.OrdinalIgnoreCase)
            || text.Contains("unexpected", StringComparison.OrdinalIgnoreCase)
            || text.Contains("недопустимый дочерний", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdUnexpected;

        if (text.Contains("incomplete content", StringComparison.OrdinalIgnoreCase)
            || text.Contains("неполное содержимое", StringComparison.OrdinalIgnoreCase)
            || text.Contains("required attribute", StringComparison.OrdinalIgnoreCase)
            || text.Contains("missing required", StringComparison.OrdinalIgnoreCase)
            || text.Contains("отсутствует обязательн", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdIncomplete;

        if (text.Contains("pattern constraint", StringComparison.OrdinalIgnoreCase)
            || text.Contains("не соответствует шаблону", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdPattern;

        if (text.Contains("enumeration constraint", StringComparison.OrdinalIgnoreCase)
            || text.Contains("списку допустимых значений", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdEnum;

        if (text.Contains("out of order", StringComparison.OrdinalIgnoreCase)
            || text.Contains("нарушен порядок", StringComparison.OrdinalIgnoreCase))
            return DocumentIssueCodes.XsdOrder;

        return DocumentIssueCodes.XsdType;
    }

    /// <summary>Что пришло: значение элемента или атрибута.</summary>
    private static string? ActualOf(object? sender, XmlSchemaException? exception)
    {
        var source = sender ?? (exception as XmlSchemaValidationException)?.SourceObject;
        if (source is XAttribute attr && attr.Value.Length > 0)
            return Truncate(attr.Value);

        return ElementOf(sender, exception) is { } element
            && !element.HasElements
            && element.Value.Length > 0
                ? Truncate(element.Value)
                : null;
    }

    private static string Truncate(string value) => value.Length <= 80 ? value : value[..80] + "…";
}
