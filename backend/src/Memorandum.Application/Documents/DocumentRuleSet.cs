using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Memorandum.Application.Documents.Xml;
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
        IReadOnlyDictionary<string, IReadOnlySet<string>>? dictionariesByCode,
        CompiledSchema? compiled = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        foreach (var issue in ManifestRules(context, schema))
            yield return issue;

        foreach (var issue in BuiltInRules(context, schema, dictionariesByCode, compiled))
            yield return issue;
    }

    /// <summary>Совместимость с тестами, передающими плоский набор значений словарей.</summary>
    public static IEnumerable<DocumentCheckIssue> Inspect(
        DocumentContext context,
        SchemaVersion? schema,
        IReadOnlySet<string>? dictionaryValues)
    {
        IReadOnlyDictionary<string, IReadOnlySet<string>>? wrapped = dictionaryValues is { Count: > 0 }
            ? new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase) { ["*"] = dictionaryValues }
            : null;
        return Inspect(context, schema, wrapped, compiled: null);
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
        SchemaVersion? schema,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? dictionariesByCode,
        CompiledSchema? compiled)
    {
        // [fix(audit-2026-12-26-v2)] Правило ИНН заказчика применимо только для схем с разделом participants/object,
        // иначе на сметной схеме (<Construction>) при добавлении участника-юрлица возникала неисправимая ошибка.
        var hasLegacyParticipantsOrObject = schema is null
            || SchemaSections.Codes(schema).Any(sec =>
                string.Equals(sec, "participants", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sec, "object", StringComparison.OrdinalIgnoreCase));

        // Юридическому лицу ИНН обязателен: без него организация не идентифицируется.
        if (hasLegacyParticipantsOrObject && IsLegalEntity(context))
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

        // [fix(form-validation)] Порядок дат сроков строительства:
        // Дата начала работ <= Дата окончания работ <= Дата ввода в эксплуатацию.
        foreach (var issue in ConstructionDatesRules(context))
            yield return issue;

        // [fix(form-validation)] Универсальная проверка взаимоисключения всех одиночных xs:choice схемы
        // (заменяет захардкоженную проверку ObjectPartsExclusiveRules и работает для любой XSD, включая Owner и ObjectParts).
        foreach (var issue in ChoiceMutualExclusionRules(context, compiled))
            yield return issue;

        // [fix(form-validation)] Уникальность имён файлов в составе проектной документации (раздел 7.13 PDF).
        foreach (var issue in UniqueProjectDocumentFileNamesRules(context))
            yield return issue;

        // [fix(form-validation)] Проверка полей-справочников строго против своего словаря (и XSD-перечисления).
        if ((dictionariesByCode is { Count: > 0 }) || compiled is not null)
        {
            foreach (var issue in DictionaryRules(context, dictionariesByCode, compiled))
                yield return issue;
        }
    }

    /// <summary>[fix(form-validation)] Проверка хронологии дат в блоках ConstructionDates.</summary>
    private static IEnumerable<DocumentCheckIssue> ConstructionDatesRules(DocumentContext context)
    {
        var dateGroups = context.ActiveFields()
            .Where(f => f.Group is { Length: > 0 } g
                        && g.EndsWith("ConstructionDates", StringComparison.OrdinalIgnoreCase))
            .GroupBy(f => $"{f.Section}::{f.Group}", StringComparer.OrdinalIgnoreCase);

        foreach (var group in dateGroups)
        {
            var beginField = group.FirstOrDefault(f => f.FieldId.EndsWith(".BeginDate", StringComparison.OrdinalIgnoreCase));
            var endField = group.FirstOrDefault(f => f.FieldId.EndsWith(".EndDate", StringComparison.OrdinalIgnoreCase));
            var opField = group.FirstOrDefault(f => f.FieldId.EndsWith(".OperationDate", StringComparison.OrdinalIgnoreCase));

            DateOnly beginDate = default;
            DateOnly endDate = default;
            DateOnly opDate = default;
            var hasBegin = beginField is not null && TryParseDate(context.Text(beginField.FieldId), out beginDate);
            var hasEnd = endField is not null && TryParseDate(context.Text(endField.FieldId), out endDate);
            var hasOp = opField is not null && TryParseDate(context.Text(opField.FieldId), out opDate);

            if (hasBegin && hasEnd && endDate < beginDate)
            {
                yield return Issue(
                    DocumentIssueCodes.ValueOutOfRange,
                    "Дата окончания работ не может быть раньше даты начала работ.",
                    definition: endField);
            }

            if (hasEnd && hasOp && opDate < endDate)
            {
                yield return Issue(
                    DocumentIssueCodes.ValueOutOfRange,
                    "Дата ввода в эксплуатацию не может быть раньше даты окончания работ.",
                    definition: opField);
            }
            else if (hasBegin && hasOp && opDate < beginDate)
            {
                yield return Issue(
                    DocumentIssueCodes.ValueOutOfRange,
                    "Дата ввода в эксплуатацию не может быть раньше даты начала работ.",
                    definition: opField);
            }
        }
    }

    /// <summary>
    /// [fix(form-validation)] Универсальная проверка всех одиночных <c>xs:choice</c> из <see cref="CompiledSchema.ChoiceSpecs"/>:
    /// в одном экземпляре родительского элемента не может быть заполнено более одной ветки выбора.
    /// </summary>
    private static IEnumerable<DocumentCheckIssue> ChoiceMutualExclusionRules(
        DocumentContext context,
        CompiledSchema? compiled)
    {
        if (compiled is not { ChoiceSpecs.Count: > 0 })
            yield break;

        var activeFields = context.ActiveFields().ToArray();

        foreach (var group in compiled.ChoiceSpecs)
        {
            if (group.Repeatable || ObjectDescriptionScope.IsObjectKindChoice(group))
                continue;

            var parentPrefix = "/" + group.ParentPath.Trim().Trim('/') + "/";
            var groupFields = activeFields
                .Where(f => f.XmlPath is { Length: > 0 } xp
                            && xp.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (groupFields.Length == 0)
                continue;

            var sectionCode = groupFields[0].Section;
            var containerDotPath = group.ParentPath.Trim('/').Replace('/', '.');
            var instances = context.GetContainerInstances(sectionCode, containerDotPath);

            for (var idx = 0; idx < instances.Count; idx++)
            {
                var inst = instances[idx];
                var filledBranches = new List<SchemaChoiceBranch>();

                foreach (var branch in group.Branches)
                {
                    var hasData = branch.Elements.Any(el =>
                        DocumentFields.TryGetPropertyIgnoreCase(inst, el, out var childVal)
                        && DocumentFields.HasAnyScalarValue(childVal));
                    if (hasData)
                        filledBranches.Add(branch);
                }

                if (filledBranches.Count <= 1)
                    continue;

                var secondBranch = filledBranches[1];
                var targetField = groupFields.FirstOrDefault(f =>
                    secondBranch.Elements.Any(el =>
                        f.XmlPath!.StartsWith($"{parentPrefix}{el}/", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(f.XmlPath, $"{parentPrefix}{el}", StringComparison.OrdinalIgnoreCase)))
                    ?? groupFields[0];

                var branchNames = string.Join("» и «", filledBranches.Select(b => b.Label));
                var suffix = instances.Count > 1 ? $" (элемент #{idx + 1})" : string.Empty;

                yield return Issue(
                    DocumentIssueCodes.MutuallyExclusive,
                    $"По схеме XSD нельзя одновременно заполнять взаимоисключающие варианты «{branchNames}»{suffix}: оставьте один вариант.",
                    definition: targetField);
            }
        }
    }

    /// <summary>
    /// [fix(form-validation)] По спецификации Минстроя (раздел 7.13 PDF) имена файлов в составе ПД должны быть уникальны в рамках документа.
    /// </summary>
    private static IEnumerable<DocumentCheckIssue> UniqueProjectDocumentFileNamesRules(DocumentContext context)
    {
        var fileNameFields = context.ActiveFields()
            .Where(f => f.XmlPath is { Length: > 0 } xp
                        && xp.EndsWith("/File/FileName", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var field in fileNameFields)
        {
            var values = context.Values(field);
            if (values.Count <= 1)
                continue;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in values)
            {
                var name = raw.Trim();
                if (name.Length > 0 && !seen.Add(name))
                    duplicates.Add(name);
            }

            foreach (var dup in duplicates)
            {
                yield return Issue(
                    DocumentIssueCodes.CrossField,
                    $"Имя файла «{dup}» повторяется: имена файлов должны быть уникальными в рамках одного документа.",
                    definition: field);
            }
        }
    }

    private static bool TryParseDate(string? text, out DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            date = default;
            return false;
        }

        if (DateOnly.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;

        if (DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            date = DateOnly.FromDateTime(dt);
            return true;
        }

        return false;
    }

    /// <summary>
    /// [fix(form-validation)] Значения полей-справочников проверяются против собственного словаря поля
    /// (или перечисления XSD по XmlPath, если словарь ещё не синхронизирован в БД).
    /// </summary>
    private static IEnumerable<DocumentCheckIssue> DictionaryRules(
        DocumentContext context,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? dictionariesByCode,
        CompiledSchema? compiled)
    {
        foreach (var (section, fieldId, dictionaryCode, value, xmlPath) in context.ReferenceValues())
        {
            IReadOnlyCollection<string>? allowed = null;

            if (dictionariesByCode is not null)
            {
                if (dictionariesByCode.TryGetValue(dictionaryCode, out var specific))
                    allowed = specific;
                else if (dictionariesByCode.TryGetValue("*", out var wildcard))
                    allowed = wildcard;
            }

            if ((allowed is null || allowed.Count == 0)
                && xmlPath is { Length: > 0 }
                && compiled is not null)
            {
                allowed = compiled.AllowedValues(xmlPath);
            }

            if (allowed is null || allowed.Count == 0)
                continue;

            if (allowed.Contains(value, StringComparer.OrdinalIgnoreCase))
                continue;

            yield return Issue(
                DocumentIssueCodes.DictionaryValue,
                $"Значение «{value}» отсутствует в справочнике: выберите значение из списка.",
                section: section,
                fieldId: fieldId);
        }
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
