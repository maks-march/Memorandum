using System.Xml.Schema;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

/// <summary>Значение справочника, выгруженное из XSD версии.</summary>
/// <param name="Code">Код справочника: <c>landcategorytype</c>, <c>documenttypes</c>.</param>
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
/// не зависят от редакции схемы и живут в коде. Остальные приходят из XSD — у редакций
/// они отличаются, поэтому хранятся вместе с версией схемы и вручную не правятся.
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
    /// Словари, которые строятся по справочникам сервиса, когда в XSD нет перечисления:
    /// регионы, ОКТМО, единицы измерения, ТЭП.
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

    /// <summary>Словари, которые приходят из XSD: по ним контур правил читает значения.</summary>
    public static IReadOnlyCollection<string> KnownCodes => Known.Keys.ToArray();

    /// <summary>Наименования справочников: постоянные схемы и домена.</summary>
    public static bool TryGetTitle(string code, out string title) =>
        Known.TryGetValue(code, out title!) || Domain.TryGetValue(code, out title!);

    /// <summary>
    /// Справочники скомпилированной схемы: перечисления её простых типов в порядке
    /// объявления. Код — имя типа строчными, как его называет поле каталога.
    /// </summary>
    public static IReadOnlyList<SchemaDictionaryValue> Extract(XmlSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var result = new List<SchemaDictionaryValue>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var type in schema.SchemaTypes.Values.OfType<XmlSchemaSimpleType>())
        {
            var code = SchemaFieldCatalog.Slug(type.QualifiedName.Name);
            var values = Values(type);

            if (code.Length == 0 || values.Count == 0 || !used.Add(code))
                continue;

            var title = TryGetTitle(code, out var known) ? known : Documentation(type) ?? code;

            for (var index = 0; index < values.Count; index++)
                result.Add(new SchemaDictionaryValue(code, title, values[index].Value, values[index].Label, index + 1));
        }

        return result;
    }

    /// <summary>
    /// Значения перечисления типа: ближайшее <c>xs:restriction</c> по цепочке базовых
    /// типов. Подпись — из <c>xs:documentation</c> значения, иначе само значение.
    /// </summary>
    internal static IReadOnlyList<(string Value, string Label)> Values(XmlSchemaSimpleType type)
    {
        var result = new List<(string Value, string Label)>();
        var seen = new HashSet<XmlSchemaType>();
        var current = type;

        while (current is not null && seen.Add(current))
        {
            if (current.Content is not XmlSchemaSimpleTypeRestriction restriction)
                return result;

            foreach (var facet in restriction.Facets.OfType<XmlSchemaEnumerationFacet>())
            {
                var value = facet.Value?.Trim();

                if (string.IsNullOrEmpty(value))
                    continue;

                var label = facet.Annotation?.Items.OfType<XmlSchemaDocumentation>()
                    .Select(documentation => Whitespace(string.Concat((documentation.Markup ?? []).Select(node => node!.InnerText))))
                    .FirstOrDefault(text => text.Length > 0);

                if (!Exists(value))
                    result.Add((value, label ?? value));
            }

            if (result.Count > 0)
                return result;

            current = restriction.BaseTypeName.Name is { Length: > 0 }
                ? null
                : restriction.BaseType as XmlSchemaSimpleType;
        }

        return result;

        bool Exists(string value) => result.Exists(item => string.Equals(item.Value, value, StringComparison.Ordinal));
    }

    /// <summary>Пояснение типа: подпись перечисления, если кода нет в известных.</summary>
    private static string? Documentation(XmlSchemaAnnotated annotated) =>
        annotated?.Annotation?.Items.OfType<XmlSchemaDocumentation>()
            .Select(documentation => Whitespace(string.Concat((documentation.Markup ?? []).Select(node => node!.InnerText))))
            .FirstOrDefault(text => text.Length > 0);

    private static string Whitespace(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
