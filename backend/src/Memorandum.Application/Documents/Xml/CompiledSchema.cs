using System.Collections.Concurrent;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>
/// Скомпилированный комплект схемы: набор XSD, порядок элементов по
/// <c>xs:sequence</c> и перечисления для проверки значений.
/// </summary>
/// <remarks>
/// Компиляция стоит секунд на 587 КБ XSD, поэтому набор собирается один раз
/// на версию комплекта и живёт в памяти: ключ — код схемы и хеш файлов.
/// </remarks>
public sealed class CompiledSchema
{
    private CompiledSchema(
        string code,
        string hash,
        XmlSchemaSet set,
        IReadOnlyDictionary<string, string[]> order,
        IReadOnlyDictionary<string, HashSet<string>> enumerations)
    {
        Code = code;
        Hash = hash;
        Set = set;
        Order = order;
        Enumerations = enumerations;
    }

    public string Code { get; }

    /// <summary>Хеш комплекта: при перезагрузке файлов набор собирается заново.</summary>
    public string Hash { get; }

    public XmlSchemaSet Set { get; }

    /// <summary>Порядок потомков: путь родителя → имена элементов в порядке схемы.</summary>
    public IReadOnlyDictionary<string, string[]> Order { get; }

    /// <summary>Допустимые значения: путь элемента → перечисление XSD.</summary>
    public IReadOnlyDictionary<string, HashSet<string>> Enumerations { get; }

    /// <summary>
    /// Собирает набор из файлов комплекта. Исключения не пробрасываются:
    /// нерабочая схема — это отказ проверки, а не 500.
    /// </summary>
    public static CompiledSchema? Compile(SchemaVersion schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var xsd = schema.PackageFiles
            .Where(file => file.Kind == SchemaFileKind.Xsd)
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToArray();

        if (xsd.Length == 0)
            return null;

        var set = new XmlSchemaSet { XmlResolver = null };
        var errors = new List<string>();

        set.ValidationEventHandler += (_, args) => errors.Add(args.Message);

        try
        {
            foreach (var file in xsd)
            {
                using var stream = new MemoryStream(file.Content);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                });

                set.Add(null, reader);
            }

            set.Compile();
        }
        catch (Exception exception) when (exception is XmlSchemaException or XmlException)
        {
            return null;
        }

        if (errors.Count > 0)
            return null;

        var order = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var enumerations = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        // Порядок и перечисления читаются от объявленных элементов: индекс по путям
        // строит схема, а не манифест — манифест описывает форму, а не XML.
        foreach (var global in set.GlobalElements.Values.OfType<XmlSchemaElement>())
            Collect(global, string.Empty, order, enumerations, []);

        return new CompiledSchema(
            schema.Code,
            schema.Sha256 ?? schema.Code,
            set,
            order,
            enumerations);
    }

    /// <summary>Позиция элемента среди потомков: <c>-1</c> — порядок схемой не задан.</summary>
    public int Position(string parentPath, string name) =>
        Order.TryGetValue(parentPath, out var names)
            ? Array.IndexOf(names, name)
            : -1;

    /// <summary>Допустимые значения элемента из <c>xs:enumeration</c>.</summary>
    public IReadOnlyCollection<string>? AllowedValues(string path) =>
        Enumerations.TryGetValue(path, out var values) ? values : null;

    private static void Collect(
        XmlSchemaElement element,
        string parentPath,
        Dictionary<string, string[]> order,
        Dictionary<string, HashSet<string>> enumerations,
        HashSet<XmlSchemaElement> visited)
    {
        var name = element.RefName.Name.Length > 0 ? element.RefName.Name : element.Name;

        if (string.IsNullOrEmpty(name))
            return;

        var path = $"{parentPath}/{name}";

        var values = EnumerationOf(element.ElementSchemaType);

        if (values is { Count: > 0 })
            enumerations[path] = values;

        if (!visited.Add(element))
            return;

        var content = element.ElementSchemaType as XmlSchemaComplexType;
        var children = ChildrenOf(content);

        if (children.Count == 0)
            return;

        order[path] = children.Select(child => child.Name ?? string.Empty).ToArray();

        foreach (var child in children)
            Collect(child, path, order, enumerations, visited);
    }

    /// <summary>Элементы схемы в порядке <c>xs:sequence</c>.</summary>
    private static List<XmlSchemaElement> ChildrenOf(XmlSchemaComplexType? type)
    {
        var result = new List<XmlSchemaElement>();

        if (type?.ContentTypeParticle is null)
            return result;

        Flatten(type.ContentTypeParticle, result);
        return result;
    }

    private static void Flatten(XmlSchemaParticle particle, List<XmlSchemaElement> result)
    {
        switch (particle)
        {
            case XmlSchemaElement element:
            {
                var name = element.RefName.Name.Length > 0 ? element.RefName.Name : element.Name;

                if (!string.IsNullOrEmpty(name))
                    result.Add(element);

                break;
            }

            case XmlSchemaGroupBase group:
                foreach (var item in group.Items.OfType<XmlSchemaParticle>())
                    Flatten(item, result);

                break;

            case XmlSchemaGroupRef { Particle: { } inner }:
                Flatten(inner, result);
                break;
        }
    }

    private static HashSet<string>? EnumerationOf(XmlSchemaType? type)
    {
        if (type is not XmlSchemaSimpleType simple || simple.Content is not XmlSchemaSimpleTypeRestriction restriction)
            return null;

        var values = restriction.Facets
            .OfType<XmlSchemaEnumerationFacet>()
            .Select(facet => facet.Value ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        return values.Count > 0 ? values : null;
    }
}

/// <summary>
/// Кэш скомпилированных комплектов: набор собирается один раз на версию и хеш файлов.
/// </summary>
/// <remarks>
/// Singleton на процесс: комплект неизменяем после публикации, поэтому кэш не нужно
/// инвалидировать — новая редакция схемы даёт другой ключ.
/// </remarks>
public sealed class SchemaSetCache
{
    /// <summary>Сколько комплектов держим: активных редакций единицы.</summary>
    private const int Capacity = 8;

    private readonly ConcurrentDictionary<string, Lazy<CompiledSchema?>> _sets = new(StringComparer.Ordinal);

    /// <summary>Набор схемы; <c>null</c> — комплект не компилируется.</summary>
    public CompiledSchema? Get(SchemaVersion? schema)
    {
        if (schema is null || schema.PackageFiles.Count == 0)
            return null;

        var key = $"{schema.Code}:{schema.Sha256}";

        var entry = _sets.GetOrAdd(
            key,
            _ => new Lazy<CompiledSchema?>(
                () => CompiledSchema.Compile(schema),
                LazyThreadSafetyMode.ExecutionAndPublication));

        // Кэш ограничен: за долгую жизнь сервиса редакций может стать много.
        if (_sets.Count > Capacity)
            Trim(key);

        return entry.Value;
    }

    /// <summary>
    /// Сброс набора версии: пересборка комплекта в админке должна поменять
    /// и то, что видит проверка документов, а не только запись версии.
    /// </summary>
    public void Invalidate(string code)
    {
        foreach (var key in _sets.Keys.Where(key => key.StartsWith($"{code}:", StringComparison.Ordinal)))
            _sets.TryRemove(key, out _);
    }

    private void Trim(string keep)
    {
        foreach (var key in _sets.Keys.Where(key => !string.Equals(key, keep, StringComparison.Ordinal)).Take(_sets.Count - Capacity))
            _sets.TryRemove(key, out _);
    }
}
