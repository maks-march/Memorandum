using System.Xml;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

/// <summary>
/// Значение справочника, выгруженное из XSD комплекта.
/// </summary>
/// <param name="Code">Код справочника: <c>land-categories</c>, <c>document-types</c>.</param>
/// <param name="Name">Наименование справочника для каталога <c>GET /dictionaries</c>.</param>
/// <param name="Value">Код значения: то, что попадает в документ и в XML.</param>
/// <param name="Label">Подпись значения в списке.</param>
/// <param name="SortOrder">Порядок в перечислении XSD: он же порядок в форме.</param>
public sealed record SchemaDictionaryValue(
    string Code,
    string Name,
    string Value,
    string Label,
    int SortOrder);

/// <summary>
/// Справочники, которые схема приносит с собой: перечисления <c>xs:enumeration</c>
/// и привязки полей каталога к ним.
/// </summary>
/// <remarks>
/// Часть словарей объявлена доменом (<c>work-types</c>, <c>object-kinds</c>): их значения
/// не зависят от редакции схемы и живут в коде. Остальные приходят из XSD — у 01.06 и
/// 01.07 они отличаются, поэтому хранятся вместе с версией схемы и не правятся вручную.
/// </remarks>
public static class SchemaDictionaries
{
    /// <summary>Словари домена: значения из кода, а не из схемы.</summary>
    public static readonly IReadOnlyDictionary<string, string> Domain = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["work-types"] = "Виды работ",
        ["object-kinds"] = "Типы объектов",
    };

    /// <summary>
    /// Словари, которые выводятся из каталога полей, когда в XSD нет перечисления:
    /// значения приходят из справочников сервиса (регионы, ОКТМО, единицы, ТЭП).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Service = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["regions"] = "Субъекты РФ",
        ["oktmo"] = "ОКТМО",
        ["units"] = "Единицы измерения",
        ["tep-catalog"] = "Каталог ТЭП",
    };

    /// <summary>
    /// Постоянные словари схемы 01.07: в перечне дополнения они названы явно, а XSD
    /// Минстроя объявляет их перечислениями без отдельного типа — поэтому коды
    /// закреплены здесь, значения всё равно берутся из <c>xs:enumeration</c>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["land-categories"] = "Категории земель",
        ["transport-infrastructure"] = "Транспортная инфраструктура",
        ["document-types"] = "Типы документации",
        ["participant-roles"] = "Роли участников",
        ["nrs-positions"] = "Должности НРС",
        ["financing-sources"] = "Источники финансирования",
        ["normative-documents"] = "Нормативные документы",
    };

    /// <summary>Код справочника по разделу: подсказка, когда поле не назвало его само.</summary>
    private static readonly IReadOnlyDictionary<string, string> BySection = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [DocumentSections.ToCode(DocumentSectionCode.Object)] = "land-categories",
        [DocumentSections.ToCode(DocumentSectionCode.Participants)] = "participant-roles",
        [DocumentSections.ToCode(DocumentSectionCode.Basis)] = "document-types",
    };

    /// <summary>Словари, которые приходят из XSD: по ним контур правил читает значения.</summary>
    public static IReadOnlyCollection<string> KnownCodes => Known.Keys.ToArray();

    /// <summary>Наименования справочников: постоянные схемы и домена.</summary>
    public static bool TryGetTitle(string code, out string title) => Known.TryGetValue(code, out title!) || Domain.TryGetValue(code, out title!);

    /// <summary>
    /// Выгружает значения справочников из XSD. Перечисление берётся первым по порядку
    /// объявления; коды словарей закреплены перечнем дополнения, потому что имена
    /// типов в XSD меняются от редакции к редакции.
    /// </summary>
    public static IReadOnlyList<SchemaDictionaryValue> Extract(
        IReadOnlyList<SchemaPackageEntry> entries,
        IReadOnlyList<SchemaField> fields)
    {
        var enumerations = ReadEnumerations(entries);

        if (enumerations.Count == 0)
            return [];

        var names = CandidateCodes(fields)
            .Where(code => !Domain.ContainsKey(code))
            .ToArray();

        if (names.Length == 0)
            return [];

        var result = new List<SchemaDictionaryValue>();
        var limit = Math.Min(names.Length, enumerations.Count);

        for (var index = 0; index < limit; index++)
        {
            var (name, values) = enumerations[index];
            var code = names[index];

            for (var order = 0; order < values.Count; order++)
            {
                var (value, label) = values[order];

                result.Add(new SchemaDictionaryValue(
                    code,
                    Known.TryGetValue(code, out var title) ? title : name,
                    value,
                    label,
                    order + 1));
            }
        }

        return result;
    }

    /// <summary>
    /// Коды словарей, которые нужны форме: сначала объявленные полями каталога,
    /// затем постоянный перечень, затем подсказка по разделу.
    /// </summary>
    private static IReadOnlyList<string> CandidateCodes(IReadOnlyList<SchemaField> fields)
    {
        var codes = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? code)
        {
            if (!string.IsNullOrWhiteSpace(code) && seen.Add(code.Trim()))
                codes.Add(code.Trim());
        }

        foreach (var field in fields)
        {
            // Справочники сервиса (регионы, ОКТМО) приходят не из XSD.
            if (!string.IsNullOrWhiteSpace(field.Dictionary) && !Service.ContainsKey(field.Dictionary))
                Add(field.Dictionary);
        }

        foreach (var code in Known.Keys)
            Add(code);

        foreach (var field in fields)
        {
            if (!string.IsNullOrWhiteSpace(field.Dictionary) || field.Kind is not (FieldKind.Reference or FieldKind.String))
                continue;

            if (BySection.TryGetValue(field.Section, out var code))
                Add(code);
        }

        return codes;
    }

    /// <summary>
    /// Перечисления XSD в порядке объявления: значения и их подписи из <c>xs:annotation</c>.
    /// </summary>
    private static List<(string Name, List<(string Value, string Label)> Values)> ReadEnumerations(
        IReadOnlyList<SchemaPackageEntry> entries)
    {
        var result = new List<(string, List<(string, string)>)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in entries.Where(entry => entry.Kind == SchemaFileKind.Xsd))
        {
            XmlDocument document;

            try
            {
                document = new XmlDocument { XmlResolver = null };

                using var stream = new MemoryStream(entry.Content);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                });

                document.Load(reader);
            }
            catch (XmlException)
            {
                // Некомпилируемый файл уже отсеян компиляцией набора: здесь он просто пропускается.
                continue;
            }

            foreach (XmlNode node in document.SelectNodes("//*[local-name()='simpleType']")!)
            {
                var name = node.Attributes?["name"]?.Value ?? string.Empty;

                if (!seen.Add($"{entry.Path}:{name}"))
                    continue;

                var values = new List<(string Value, string Label)>();

                foreach (XmlNode restriction in node.SelectNodes("*[local-name()='restriction']")!)
                {
                    foreach (XmlNode enumeration in restriction.SelectNodes("*[local-name()='enumeration']")!)
                    {
                        var value = enumeration.Attributes?["value"]?.Value?.Trim();

                        if (string.IsNullOrEmpty(value))
                            continue;

                        var label = enumeration
                            .SelectSingleNode(".//*[local-name()='appinfo'] | .//*[local-name()='documentation']")
                            ?.InnerText.Trim();

                        values.Add((value, string.IsNullOrWhiteSpace(label) ? value : label));
                    }
                }

                if (values.Count > 0)
                    result.Add((name, values));
            }
        }

        return result;
    }
}
