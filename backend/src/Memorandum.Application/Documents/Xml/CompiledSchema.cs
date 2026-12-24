using Memorandum.Application.Common;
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
        IReadOnlyDictionary<string, HashSet<string>> enumerations,
        IReadOnlySet<string> repeatablePaths,
        IReadOnlySet<string> optionalPaths,
        IReadOnlyDictionary<string, string[]> requiredChildren,
        IReadOnlyDictionary<string, string[]> choiceGroups,
        IReadOnlyDictionary<string, string> defaultValues,
        IReadOnlyDictionary<string, string> patterns)
    {
        Code = code;
        Hash = hash;
        Set = set;
        Order = order;
        Enumerations = enumerations;
        RepeatablePaths = repeatablePaths;
        OptionalPaths = optionalPaths;
        RequiredChildren = requiredChildren;
        ChoiceGroups = choiceGroups;
        DefaultValues = defaultValues;
        Patterns = patterns;
    }

    public string Code { get; }

    /// <summary>Хеш комплекта: при перезагрузке файлов набор собирается заново.</summary>
    public string Hash { get; }

    public XmlSchemaSet Set { get; }

    /// <summary>Порядок потомков: путь родителя → имена элементов в порядке схемы.</summary>
    public IReadOnlyDictionary<string, string[]> Order { get; }

    /// <summary>Допустимые значения: путь элемента → перечисление XSD.</summary>
    public IReadOnlyDictionary<string, HashSet<string>> Enumerations { get; }

    // [fix(form-validation)] Метаданные XSD для повторяющихся блоков, опциональных композитов,
    // xs:choice, значений по умолчанию и регулярных ограничений (без миграций БД).
    public IReadOnlySet<string> RepeatablePaths { get; }

    public IReadOnlySet<string> OptionalPaths { get; }

    public IReadOnlyDictionary<string, string[]> RequiredChildren { get; }

    public IReadOnlyDictionary<string, string[]> ChoiceGroups { get; }

    public IReadOnlyDictionary<string, string> DefaultValues { get; }

    public IReadOnlyDictionary<string, string> Patterns { get; }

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

        var set = SafeXml.SchemaSet();
        var errors = new List<string>();

        set.ValidationEventHandler += (_, args) => errors.Add(args.Message);

        try
        {
            foreach (var file in xsd)
            {
                using var stream = new MemoryStream(file.Content);
                using var reader = XmlReader.Create(stream, SafeXml.ReaderSettings());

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
        var repeatablePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var optionalPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var requiredChildren = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var choiceGroups = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var defaultValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var patterns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Порядок и перечисления читаются от объявленных элементов: индекс по путям
        // строит схема, а не манифест — манифест описывает форму, а не XML.
        foreach (var global in set.GlobalElements.Values.OfType<XmlSchemaElement>())
            Collect(
                global,
                string.Empty,
                order,
                enumerations,
                repeatablePaths,
                optionalPaths,
                requiredChildren,
                choiceGroups,
                defaultValues,
                patterns,
                []);

        return new CompiledSchema(
            schema.Code,
            schema.Sha256 ?? schema.Code,
            set,
            order,
            enumerations,
            repeatablePaths,
            optionalPaths,
            requiredChildren,
            choiceGroups,
            defaultValues,
            patterns);
    }

    /// <summary>Позиция элемента среди потомков: <c>-1</c> — порядок схемой не задан.</summary>
    public int Position(string parentPath, string name) =>
        Order.TryGetValue(parentPath, out var names)
            ? Array.IndexOf(names, name)
            : -1;

    /// <summary>Допустимые значения элемента из <c>xs:enumeration</c>.</summary>
    public IReadOnlyCollection<string>? AllowedValues(string path) =>
        Enumerations.TryGetValue(path, out var values) ? values : null;

    // [fix(form-validation)] Обход с защитой от циклов по стеку типов (activeTypes), а не по глобальному HashSet<XmlSchemaElement>,
    // чтобы повторно используемые сложные типы (tObjectAddress, tMainTEI, TLegal и др.) индексировались по всем путям.
    private static void Collect(
        XmlSchemaElement element,
        string parentPath,
        Dictionary<string, string[]> order,
        Dictionary<string, HashSet<string>> enumerations,
        HashSet<string> repeatablePaths,
        HashSet<string> optionalPaths,
        Dictionary<string, string[]> requiredChildren,
        Dictionary<string, string[]> choiceGroups,
        Dictionary<string, string> defaultValues,
        Dictionary<string, string> patterns,
        HashSet<XmlSchemaType> activeTypes)
    {
        var name = element.RefName.Name.Length > 0 ? element.RefName.Name : element.Name;

        if (string.IsNullOrEmpty(name))
            return;

        var path = $"{parentPath}/{name}";

        if (element.MaxOccurs > 1 || string.Equals(element.MaxOccursString, "unbounded", StringComparison.OrdinalIgnoreCase))
            repeatablePaths.Add(path);

        if (element.MinOccurs == 0)
            optionalPaths.Add(path);

        var defaultVal = element.DefaultValue ?? element.FixedValue;
        if (!string.IsNullOrWhiteSpace(defaultVal))
            defaultValues[path] = defaultVal.Trim();

        var values = EnumerationOf(element.ElementSchemaType);

        if (values is { Count: > 0 })
            enumerations[path] = values;

        if (PatternOf(element.ElementSchemaType) is { Length: > 0 } pattern)
            patterns[path] = pattern;

        if (element.ElementSchemaType is not XmlSchemaComplexType content)
            return;

        if (!activeTypes.Add(content))
            return;

        try
        {
            foreach (var attr in content.AttributeUses.Values.OfType<XmlSchemaAttribute>())
            {
                var attrName = !string.IsNullOrEmpty(attr.QualifiedName.Name) ? attr.QualifiedName.Name : attr.Name;
                if (string.IsNullOrEmpty(attrName))
                    continue;

                var attrPath = $"{path}/@{attrName}";
                var attrEnum = EnumerationOf(attr.AttributeSchemaType);
                if (attrEnum is { Count: > 0 })
                    enumerations[attrPath] = attrEnum;
                if (PatternOf(attr.AttributeSchemaType) is { Length: > 0 } attrPattern)
                    patterns[attrPath] = attrPattern;
            }

            var children = ChildrenOf(content);

            if (children.Count == 0)
                return;

            order[path] = children.Select(child => ChildName(child)).Where(n => n.Length > 0).ToArray();

            var reqNames = new List<string>();
            var choiceNames = new List<string>();
            CollectStructure(content.ContentTypeParticle, inChoice: false, reqNames, choiceNames);

            if (reqNames.Count > 0)
                requiredChildren[path] = reqNames.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

            if (choiceNames.Count > 1)
                choiceGroups[path] = choiceNames.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

            foreach (var child in children)
                Collect(
                    child,
                    path,
                    order,
                    enumerations,
                    repeatablePaths,
                    optionalPaths,
                    requiredChildren,
                    choiceGroups,
                    defaultValues,
                    patterns,
                    activeTypes);
        }
        finally
        {
            activeTypes.Remove(content);
        }
    }

    private static string ChildName(XmlSchemaElement element) =>
        element.RefName.Name.Length > 0 ? element.RefName.Name : element.Name ?? string.Empty;

    private static void CollectStructure(
        XmlSchemaParticle? particle,
        bool inChoice,
        List<string> requiredChildren,
        List<string> choiceOptions)
    {
        switch (particle)
        {
            case XmlSchemaElement element:
            {
                var name = ChildName(element);
                if (name.Length == 0)
                    break;

                if (inChoice)
                    choiceOptions.Add(name);
                else if (element.MinOccurs > 0)
                    requiredChildren.Add(name);
                break;
            }

            case XmlSchemaChoice choice:
            {
                var localOptions = new List<string>();
                foreach (var item in choice.Items.OfType<XmlSchemaParticle>())
                    CollectStructure(item, inChoice: true, requiredChildren, localOptions);

                if (localOptions.Count > 1)
                    choiceOptions.AddRange(localOptions);
                break;
            }

            case XmlSchemaGroupBase group:
                foreach (var item in group.Items.OfType<XmlSchemaParticle>())
                    CollectStructure(item, inChoice, requiredChildren, choiceOptions);
                break;

            case XmlSchemaGroupRef { Particle: { } inner }:
                CollectStructure(inner, inChoice, requiredChildren, choiceOptions);
                break;
        }
    }

    private static string? PatternOf(XmlSchemaType? type)
    {
        var seen = new HashSet<XmlSchemaType>();
        var current = type as XmlSchemaSimpleType;

        while (current is not null && seen.Add(current))
        {
            if (current.Content is not XmlSchemaSimpleTypeRestriction restriction)
                return null;

            var pattern = restriction.Facets
                .OfType<XmlSchemaPatternFacet>()
                .Select(facet => facet.Value)
                .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

            if (pattern is not null)
                return pattern;

            var baseType = current.BaseXmlSchemaType as XmlSchemaSimpleType;
            current = baseType is not null && baseType.QualifiedName.Namespace != XmlSchema.Namespace
                ? baseType
                : null;
        }

        return null;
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
        var seen = new HashSet<XmlSchemaType>();
        var current = type as XmlSchemaSimpleType;

        while (current is not null && seen.Add(current))
        {
            if (current.Content is not XmlSchemaSimpleTypeRestriction restriction)
                return null;

            var values = restriction.Facets
                .OfType<XmlSchemaEnumerationFacet>()
                .Select(facet => facet.Value ?? string.Empty)
                .ToHashSet(StringComparer.Ordinal);

            if (values.Count > 0)
                return values;

            var baseType = current.BaseXmlSchemaType as XmlSchemaSimpleType;
            current = baseType is not null && baseType.QualifiedName.Namespace != XmlSchema.Namespace
                ? baseType
                : null;
        }

        return null;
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
