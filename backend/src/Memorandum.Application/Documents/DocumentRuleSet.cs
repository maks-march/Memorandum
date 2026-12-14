using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>
/// Контур правил: условная обязательность, связи полей, словари, суммы и
/// взаимоисключения.
/// </summary>
/// <remarks>
/// Условная обязательность приходит из манифеста: правило поля — «когда выполнено
/// условие, поле обязательно». Встроенные правила описывают требования, которые нельзя
/// потерять при загрузке схемы: ИНН для юридического лица, адрес трассы для линейного
/// объекта, сумма ТЭП по строкам, взаимоисключение видов документации.
/// </remarks>
internal static partial class DocumentRuleSet
{
    /// <summary>Правила контура: замечания по содержимому и участникам документа.</summary>
    public static IEnumerable<DocumentCheckIssue> Inspect(
        DocumentContext context,
        SchemaVersion? schema,
        IReadOnlySet<string>? dictionaryValues)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (var issue in ManifestRules(context, schema))
            yield return issue;

        foreach (var issue in BuiltInRules(context, dictionaryValues))
            yield return issue;
    }

    /// <summary>
    /// Условие правила: <c>object.objectKind == 'Linear'</c>, <c>!=</c>, число и дата
    /// тоже сравниваются. Значение поля ищется в разделе по короткому имени.
    /// </summary>
    public static bool Matches(string? expression, DocumentContext context)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return false;

        var match = Condition().Match(expression.Trim());

        if (!match.Success)
            return true;

        var left = context.Text(match.Groups[1].Value);
        var right = match.Groups[3].Value.Trim().Trim('\'', '"');

        var equal = Compare(left, right);
        return match.Groups[2].Value == "==" ? equal : !equal;
    }

    /// <summary>Сравнение значений: числа — числами, остальное — без учёта регистра.</summary>
    private static bool Compare(string? left, string right)
    {
        if (string.IsNullOrWhiteSpace(left))
            return false;

        if (decimal.TryParse(
                left.Replace(" ", string.Empty).Replace(',', '.'),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var leftNumber)
            && decimal.TryParse(
                right.Replace(" ", string.Empty).Replace(',', '.'),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var rightNumber))
            return leftNumber == rightNumber;

        return string.Equals(left.Trim(), right, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^([\w.]+)\s*(==|!=)\s*(.+)$")]
    private static partial Regex Condition();

    /// <summary>Условные правила манифеста: поле обязательно, когда выполнено условие.</summary>
    private static IEnumerable<DocumentCheckIssue> ManifestRules(DocumentContext context, SchemaVersion? schema)
    {
        if (schema is null)
            yield break;

        foreach (var field in schema.Fields.Where(field => field.Rules is { Length: > 0 }))
        {
            foreach (var rule in ParseRules(field.Rules!))
            {
                if (!rule.Required || !Matches(rule.When, context))
                    continue;

                // Поле-файл заполняется вложением: в JSON содержимого его нет.
                if (IsFile(field) ? context.HasAttachment(field.FieldId) : context.HasValue(field))
                    continue;

                // Поле-файл заполняется вложением: без файла замечание называется иначе,
                // чтобы клиент предложил загрузить документ, а не ввести текст.
                yield return Issue(
                    IsFile(field) ? DocumentIssueCodes.AttachedFileMissing : DocumentIssueCodes.ConditionalRequired,
                    rule.Message is { Length: > 0 } ? rule.Message : $"Заполните поле «{field.Label}».",
                    field,
                    section: field.Section);
            }
        }
    }

    /// <summary>Поле заполняется файлом: у него формат <c>file</c>.</summary>
    private static bool IsFile(SchemaField field) =>
        string.Equals(field.Format, "file", StringComparison.OrdinalIgnoreCase);

    /// <summary>Правила манифеста строкой: нерабочая запись не должна ломать проверку.</summary>
    private static IReadOnlyList<ManifestRule> ParseRules(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ManifestRule[]>(
                       json,
                       new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                   ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private sealed record ManifestRule(string? When, bool Required, string? Message);

    /// <summary>
    /// Встроенные правила: требования ТЗ, которые не описываются каталогом полей.
    /// </summary>
    private static IEnumerable<DocumentCheckIssue> BuiltInRules(
        DocumentContext context,
        IReadOnlySet<string>? dictionaryValues)
    {
        // Юридическому лицу ИНН обязателен: без него организация не идентифицируется.
        if (IsLegalEntity(context))
        {
            var inn = context.Text("participants.customer.inn") ?? context.Text("object.inn");

            if (string.IsNullOrWhiteSpace(inn))
            {
                yield return Issue(
                    DocumentIssueCodes.ConditionalRequired,
                    "Для юридического лица ИНН обязателен.",
                    section: "participants",
                    fieldId: "participants.customer.inn");
            }
        }

        // Линейному объекту нужен адрес трассы: он попадает в XML отдельным элементом.
        if (string.Equals(context.Text("object.objectKind"), "Linear", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(context.Text("object.address"))
            && string.IsNullOrWhiteSpace(context.Snapshot.AddressText))
        {
            yield return Issue(
                DocumentIssueCodes.ConditionalRequired,
                "Для линейного объекта адрес трассы обязателен.",
                section: "object",
                fieldId: "object.address");
        }

        // Сумма ТЭП по строкам должна совпадать с итогом, если оба значения заполнены.
        if (context.TryNumber("tep.total", out var total)
            && context.SumRows("tep.rows", "tep.rows.value") is { Count: > 0 } rows)
        {
            var sum = rows.Sum();

            if (sum != total)
            {
                yield return Issue(
                    DocumentIssueCodes.SumMismatch,
                    $"Сумма показателей ТЭП ({sum.ToString(CultureInfo.InvariantCulture)}) "
                    + $"не совпадает с итогом ({total.ToString(CultureInfo.InvariantCulture)}).",
                    section: "tep",
                    fieldId: "tep.total");
            }
        }

        // Документация не может быть одновременно проектной и рабочей.
        if (context.HasValue("composition.projectDocumentation")
            && context.HasValue("composition.workingDocumentation"))
        {
            yield return Issue(
                DocumentIssueCodes.MutuallyExclusive,
                "Раздел «Состав ПД» не может одновременно содержать проектную и рабочую документацию.",
                section: "composition",
                fieldId: "composition.projectDocumentation");
        }

        // Значение из справочника должно быть в нём: код приходит от клиента, а не из списка.
        if (dictionaryValues is { Count: > 0 })
        {
            foreach (var issue in DictionaryRules(context, dictionaryValues))
                yield return issue;
        }
    }

    /// <summary>Значения полей-справочников против словаря версии схемы.</summary>
    private static IEnumerable<DocumentCheckIssue> DictionaryRules(
        DocumentContext context,
        IReadOnlySet<string> dictionaryValues)
    {
        foreach (var (fieldId, value) in context.ReferenceValues())
        {
            if (dictionaryValues.Contains(value))
                continue;

            yield return Issue(
                DocumentIssueCodes.DictionaryValue,
                $"Значение «{value}» отсутствует в справочнике: выберите значение из списка.",
                section: DocumentSections.ToCode(SectionOf(fieldId)),
                fieldId: fieldId);
        }
    }

    /// <summary>Раздел по идентификатору поля: «tep.area» → <c>tep</c>.</summary>
    private static DocumentSectionCode SectionOf(string fieldId)
    {
        var dot = fieldId.IndexOf('.', StringComparison.Ordinal);
        var code = dot > 0 ? fieldId[..dot] : fieldId;

        return DocumentSections.ParseCode(code) ?? DocumentSectionCode.Extra;
    }

    /// <summary>Заказчик — юридическое лицо: тип стороны приходит из карточки участника.</summary>
    private static bool IsLegalEntity(DocumentContext context) =>
        context.Participants.Any(participant =>
            participant.Kind == DocumentParticipantKind.Customer
            && participant.PartyType is PartyType.Organization or PartyType.Foreign);

    private static DocumentCheckIssue Issue(
        string code,
        string message,
        SchemaField? definition = null,
        string? section = null,
        string? fieldId = null)
    {
        // Раздел замечания — код из манифеста: у разделов ПЗ он совпадает с перечислением.
        var sectionCode = section ?? definition?.Section;

        return
        new(
            DocumentIssueSeverity.Error,
            code,
            message,
            section: DocumentSections.ParseCode(sectionCode),
            field: fieldId ?? definition?.FieldId,
            DocumentContour.Rules,
            definition?.XmlPath,
            sectionCode);
    }
}
