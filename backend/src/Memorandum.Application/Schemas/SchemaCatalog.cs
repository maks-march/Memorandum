using System.Xml;
using System.Xml.Schema;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

/// <summary>Что объявляет комплект схемы: типы, ключи, словари и элементы.</summary>
/// <param name="ComplexTypes">Именованные сложные типы XSD.</param>
/// <param name="SimpleTypes">Именованные простые типы XSD.</param>
/// <param name="Keys">Ключи и уникальности: <c>xs:key</c>, <c>xs:unique</c>, <c>xs:keyref</c>.</param>
/// <param name="Dictionaries">Словари версии: код, наименование и число значений.</param>
/// <param name="Elements">Элементы верхнего уровня, объявленные в схеме.</param>
public sealed record SchemaCatalogDto(
    IReadOnlyList<string> ComplexTypes,
    IReadOnlyList<string> SimpleTypes,
    int Keys,
    IReadOnlyList<SchemaCatalogDictionaryDto> Dictionaries,
    IReadOnlyList<string> Elements);

/// <summary>Словарь версии схемы в каталоге админки.</summary>
/// <param name="Code">Код справочника.</param>
/// <param name="Name">Наименование для формы.</param>
/// <param name="Values">Сколько значений объявлено в версии.</param>
public sealed record SchemaCatalogDictionaryDto(string Code, string Name, int Values);

/// <summary>
/// Каталог скомпилированного комплекта: что объявлено и что из этого ушло в словари.
/// </summary>
/// <remarks>
/// Читается по собранному набору схем: файлы уже разобраны при публикации версии,
/// второй раз архив не распаковывается. Безымянные типы внутри элементов не считаются —
/// на них нельзя сослаться из манифеста полей.
/// </remarks>
public static class SchemaCatalog
{
    public static SchemaCatalogDto Read(
        SchemaVersion version,
        XmlSchemaSet set,
        IReadOnlyList<Domain.Dictionaries.Dictionary> dictionaries)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(dictionaries);

        var complexTypes = new List<string>();
        var simpleTypes = new List<string>();
        var elements = new List<string>();

        foreach (var schema in set.Schemas().OfType<XmlSchema>())
        {
            complexTypes.AddRange(Names(schema.SchemaTypes.Values.OfType<XmlSchemaComplexType>().Select(type => type.QualifiedName)));
            simpleTypes.AddRange(Names(schema.SchemaTypes.Values.OfType<XmlSchemaSimpleType>().Select(type => type.QualifiedName)));
            elements.AddRange(Names(schema.Elements.Values.OfType<XmlSchemaElement>().Select(element => element.QualifiedName)));
        }

        return new SchemaCatalogDto(
            Sorted(complexTypes),
            Sorted(simpleTypes),
            Keys(set),
            Dictionaries(version, dictionaries),
            Sorted(elements));
    }

    private static IReadOnlyList<string> Sorted(IEnumerable<string> names) =>
        names.Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();

    private static IEnumerable<string> Names(IEnumerable<XmlQualifiedName> names) =>
        names.Select(name => name.Name).Where(name => !string.IsNullOrWhiteSpace(name));

    /// <summary>Ключи набора: объявленные у элементов и внутри их сложных типов.</summary>
    private static int Keys(XmlSchemaSet set) =>
        set.Schemas().OfType<XmlSchema>().Sum(schema => Keys(schema.Items.OfType<XmlSchemaElement>()));

    private static int Keys(IEnumerable<XmlSchemaElement> elements) =>
        elements.Sum(element =>
            (element.Constraints.Count)
            + (element.SchemaType is XmlSchemaComplexType type
                ? Keys(type.ContentTypeParticle)
                : 0));

    private static int Keys(XmlSchemaParticle? particle) =>
        particle switch
        {
            null => 0,
            XmlSchemaGroupBase group => Keys(group.Items.OfType<XmlSchemaElement>()),
            _ => 0,
        };

    /// <summary>
    /// Словари версии: коды из каталога полей и объявлений XSD, значения — из БД,
    /// куда их положила компиляция комплекта.
    /// </summary>
    private static IReadOnlyList<SchemaCatalogDictionaryDto> Dictionaries(
        SchemaVersion version,
        IReadOnlyList<Domain.Dictionaries.Dictionary> dictionaries)
    {
        var counts = dictionaries
            .Where(item => item.ReferenceCode is { Length: > 0 })
            .GroupBy(item => item.ReferenceCode!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        var codes = version.Fields
            .Select(field => field.Dictionary ?? string.Empty)
            .Concat(SchemaDictionaries.KnownCodes)
            // Справочники сервиса (регионы, ОКТМО, единицы) живут в коде, а не в версии схемы.
            .Where(code => code.Length > 0 && !SchemaDictionaries.Service.ContainsKey(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => code, StringComparer.Ordinal);

        return codes
            .Select(code => new SchemaCatalogDictionaryDto(
                code,
                SchemaDictionaries.TryGetTitle(code, out var title) ? title : code,
                counts.TryGetValue(code, out var values) ? values : 0))
            .ToArray();
    }
}
