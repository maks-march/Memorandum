using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>
/// Сборка XML пояснительной записки по каталогу полей версии схемы.
/// </summary>
/// <remarks>
/// Структура берётся из <see cref="SchemaField.XmlPath"/>: путь «/Документ/ТЭП/Площадь»
/// задаёт корень и вложенность элементов. Поля без пути в XML не попадают.
/// Порядок элементов задаёт <c>xs:sequence</c> скомпилированной схемы: порядок каталога
/// описывает форму, а не выгрузку, и на полной схеме расходится с ней.
/// Пространство имён — <see cref="SchemaVersion.TargetNamespace"/> корневого XSD,
/// иначе выгрузка не пройдёт проверку по схеме.
/// </remarks>
public static class DocumentXmlBuilder
{
    /// <summary>
    /// Версия правил сериализации: растёт при любом изменении выгрузки, чтобы
    /// сохранённый артефакт можно было отличить от собранного по новым правилам.
    /// </summary>
    // [fix(form-validation)] Версия 3: добавлена поддержка mixed="true" (#text) и атрибутов xsi:noNamespaceSchemaLocation.
    public const int SerializerVersion = 3;

    private static readonly XNamespace XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>XML документа: значения из разделов, разложенные по путям каталога.</summary>
    public static XDocument Build(
        string? dataJson,
        SchemaVersion schema,
        CompiledSchema? compiled = null,
        ObjectKind? objectKind = null)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var sections = DocumentFields.Sections(dataJson);
        var rootName = string.Empty;

        foreach (var field in schema.Fields.OrderBy(field => field.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(field.XmlPath))
                continue;

            var segments = PathSegments(field.XmlPath);

            if (segments.Length < 2)
                continue;

            rootName = segments[0];
            break;
        }

        if (rootName.Length == 0)
            rootName = "Документ";

        // [fix(form-validation)] По спецификации Минстроя (раздел 7.48 PDF) корневой элемент схемы без targetNamespace
        // должен указывать xmlns:xsi и xsi:noNamespaceSchemaLocation на имя XSD-файла.
        var root = new XElement(Name(rootName, schema.TargetNamespace));
        if (string.IsNullOrWhiteSpace(schema.TargetNamespace)
            && !string.IsNullOrWhiteSpace(schema.EntryPoint)
            && schema.EntryPoint.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase))
        {
            root.SetAttributeValue(XNamespace.Xmlns + "xsi", XsiNamespace.NamespaceName);
            root.SetAttributeValue(XsiNamespace + "noNamespaceSchemaLocation", schema.EntryPoint.Trim());
        }

        // [fix(form-validation)] Универсально отфильтровываем неактивные ветки одиночных xs:choice
        // по CompiledSchema.ChoiceSpecs (и ObjectKind), чтобы не сериализовать чужой вариант.
        var activeFields = schema.Fields
            .OrderBy(field => field.SortOrder)
            .Where(field =>
            {
                if (string.IsNullOrWhiteSpace(field.XmlPath))
                    return false;
                var segs = PathSegments(field.XmlPath);
                if (segs.Length < 2 || !string.Equals(segs[0], rootName, StringComparison.Ordinal))
                    return false;
                sections.TryGetValue(field.Section, out var secData);
                return !ObjectDescriptionScope.IsInactiveBranch(field, objectKind, secData, compiled, field.Section);
            })
            .ToArray();

        // [fix(form-validation)] Строим XML с поддержкой массивов объектов (MainTEI[], ObjectPart[], Resource[] и др.),
        // атрибутов (/@Attr) и нормализации xs:dateTime.
        var nodeTree = BuildSpecTree(activeFields);
        var handledByTree = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var handledSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sectionGroup in activeFields.GroupBy(f => f.Section, StringComparer.OrdinalIgnoreCase))
        {
            if (!sections.TryGetValue(sectionGroup.Key, out var sectionJson)
                || sectionJson.ValueKind != JsonValueKind.Object)
                continue;

            var effectiveJson = DocumentFields.TryGetPropertyIgnoreCase(sectionJson, rootName, out var wrappedRoot)
                                && wrappedRoot.ValueKind == JsonValueKind.Object
                ? wrappedRoot
                : sectionJson;

            var sectionPrefix = sectionGroup.Key + ".";
            var rootPrefix = rootName + ".";
            var hasNestedMatch = sectionGroup.Any(f =>
            {
                var rel = f.FieldId.StartsWith(sectionPrefix, StringComparison.OrdinalIgnoreCase)
                    ? f.FieldId[sectionPrefix.Length..]
                    : f.FieldId.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                        ? f.FieldId[rootPrefix.Length..]
                        : f.FieldId;
                var first = rel.Split('.')[0];
                return DocumentFields.TryGetPropertyIgnoreCase(effectiveJson, first, out _)
                       || DocumentFields.TryGetPropertyIgnoreCase(effectiveJson, first.TrimStart('@'), out _);
            });

            if (hasNestedMatch && nodeTree.Children.Count > 0)
            {
                var beforeCount = handledByTree.Count;
                PopulateFromJson(
                    root,
                    nodeTree,
                    effectiveJson,
                    schema.TargetNamespace,
                    sectionGroup.Key,
                    handledByTree);
                // Помечаем раздел как обработанный деревом только если PopulateFromJson действительно
                // сопоставил поля по XML-именам (плоские legacy-разделы вроде {"area":"1200,5"} идут в запасной проход).
                if (handledByTree.Count > beforeCount)
                    handledSections.Add(sectionGroup.Key);
            }
        }

        // Запасной проход для плоских схем (где ключи JSON не совпадают с сегментами XmlPath, например objectName -> /Документ/Объект/Наименование).
        // [fix(audit-2026-12-26)] Для разделов, уже обработанных рекурсивным PopulateFromJson, плоский фолбэк пропускаем,
        // чтобы короткие имена вроде Name/GUID/Type не порождали фантомные поддеревья в незаполненных блоках.
        foreach (var field in activeFields)
        {
            if (handledByTree.Contains(field.FieldId) || handledSections.Contains(field.Section))
                continue;

            var segments = PathSegments(field.XmlPath!);
            sections.TryGetValue(field.Section, out var data);

            if (!DocumentFields.TryGetValues(data, field.Section, field, out var values))
                continue;

            foreach (var value in values)
                Add(root, segments[1..], Normalize(value, field.Kind, field.Format, field.XmlPath), schema.TargetNamespace);
        }

        // Порядок схемы применяется после сборки: элементы уже на месте,
        // и менять их местами дешевле, чем выстраивать обход каталога.
        if (compiled is not null)
            Sort(root, compiled);

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    private sealed class XmlSpecNode(string xmlName, bool isAttribute = false, bool isTextContent = false)
    {
        public string XmlName { get; } = xmlName;
        public bool IsAttribute { get; } = isAttribute;
        public bool IsTextContent { get; } = isTextContent;
        public SchemaField? LeafField { get; set; }
        public Dictionary<string, XmlSpecNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static XmlSpecNode BuildSpecTree(IReadOnlyList<SchemaField> fields)
    {
        var rootSpec = new XmlSpecNode(string.Empty);

        foreach (var field in fields)
        {
            var segments = PathSegments(field.XmlPath!);
            var current = rootSpec;

            for (var i = 1; i < segments.Length; i++)
            {
                var seg = segments[i];
                var isAttr = seg.StartsWith('@');
                var isText = string.Equals(seg, "#text", StringComparison.Ordinal);
                var key = seg;

                if (!current.Children.TryGetValue(key, out var next))
                {
                    next = new XmlSpecNode(isAttr ? seg[1..] : seg, isAttr, isText);
                    current.Children[key] = next;
                }

                current = next;
            }

            current.LeafField = field;
        }

        return rootSpec;
    }

    private static void PopulateFromJson(
        XElement parentXml,
        XmlSpecNode spec,
        JsonElement jsonObj,
        string? targetNamespace,
        string sectionCode,
        HashSet<string> handledFields)
    {
        foreach (var (key, childSpec) in spec.Children)
        {
            var propFound = DocumentFields.TryGetPropertyIgnoreCase(jsonObj, key, out var childJson)
                || (childSpec.IsAttribute && DocumentFields.TryGetPropertyIgnoreCase(jsonObj, childSpec.XmlName, out childJson));

            if (!propFound)
                continue;

            if (childSpec.LeafField is { } leaf && childSpec.Children.Count == 0)
            {
                if (!string.Equals(leaf.Section, sectionCode, StringComparison.OrdinalIgnoreCase))
                    continue;

                handledFields.Add(leaf.FieldId);
                EmitLeaf(parentXml, childSpec, leaf, childJson, targetNamespace);
                continue;
            }

            if (childJson.ValueKind == JsonValueKind.Array)
            {
                MarkSubtreeHandled(childSpec, sectionCode, handledFields);
                foreach (var item in childJson.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object || !DocumentFields.HasAnyScalarValue(item))
                        continue;

                    var elem = new XElement(Name(childSpec.XmlName, targetNamespace));
                    PopulateFromJson(elem, childSpec, item, targetNamespace, sectionCode, handledFields);
                    if (elem.HasElements || elem.HasAttributes || !string.IsNullOrWhiteSpace(elem.Value))
                        parentXml.Add(elem);
                }
            }
            else if (childJson.ValueKind == JsonValueKind.Object && DocumentFields.HasAnyScalarValue(childJson))
            {
                MarkSubtreeHandled(childSpec, sectionCode, handledFields);
                var existing = parentXml.Element(Name(childSpec.XmlName, targetNamespace));
                var elem = existing ?? new XElement(Name(childSpec.XmlName, targetNamespace));
                PopulateFromJson(elem, childSpec, childJson, targetNamespace, sectionCode, handledFields);
                if (existing is null && (elem.HasElements || elem.HasAttributes || !string.IsNullOrWhiteSpace(elem.Value)))
                    parentXml.Add(elem);
            }
        }
    }

    private static void MarkSubtreeHandled(XmlSpecNode spec, string sectionCode, HashSet<string> handledFields)
    {
        if (spec.LeafField is { } leaf && string.Equals(leaf.Section, sectionCode, StringComparison.OrdinalIgnoreCase))
            handledFields.Add(leaf.FieldId);

        foreach (var child in spec.Children.Values)
            MarkSubtreeHandled(child, sectionCode, handledFields);
    }

    private static void EmitLeaf(
        XElement parentXml,
        XmlSpecNode spec,
        SchemaField field,
        JsonElement valueNode,
        string? targetNamespace)
    {
        if (!DocumentFields.IsFilled(valueNode))
            return;

        if (valueNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in valueNode.EnumerateArray())
            {
                if (!DocumentFields.IsFilled(item) || item.ValueKind == JsonValueKind.Object)
                    continue;
                var raw = item.ValueKind == JsonValueKind.String ? item.GetString()!.Trim() : item.GetRawText();
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                var normalized = Normalize(raw, field.Kind, field.Format, field.XmlPath);
                if (spec.IsAttribute)
                    parentXml.SetAttributeValue(spec.XmlName, normalized);
                else if (spec.IsTextContent)
                    parentXml.AddFirst(new XText(normalized));
                else
                    parentXml.Add(new XElement(Name(spec.XmlName, targetNamespace), normalized));
            }
            return;
        }

        if (valueNode.ValueKind == JsonValueKind.Object)
            return;

        var text = valueNode.ValueKind == JsonValueKind.String ? valueNode.GetString()!.Trim() : valueNode.GetRawText();
        if (string.IsNullOrWhiteSpace(text))
            return;

        var norm = Normalize(text, field.Kind, field.Format, field.XmlPath);
        if (spec.IsAttribute)
            parentXml.SetAttributeValue(spec.XmlName, norm);
        else if (spec.IsTextContent)
            parentXml.AddFirst(new XText(norm));
        else
            parentXml.Add(new XElement(Name(spec.XmlName, targetNamespace), norm));
    }

    /// <summary>
    /// XML строкой: так его хешируют, сохраняют и отдают клиенту.
    /// </summary>
    /// <remarks>
    /// Формат фиксирован контрактом: декларация без BOM, отступ в два пробела,
    /// перевод строки <c>\n</c>, даты и числа — в инвариантной культуре. Тот же
    /// <c>data</c> с той же версией сериализатора даёт тот же <c>sha256</c>.
    /// </remarks>
    public static string BuildString(
        string? dataJson,
        SchemaVersion schema,
        CompiledSchema? compiled = null,
        ObjectKind? objectKind = null) =>
        Format(Build(dataJson, schema, compiled, objectKind));

    /// <summary>Сериализация документа с настройками выгрузки: отступы и перевод строки.</summary>
    public static string Format(XDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var settings = new XmlWriterSettings
        {
            // Декларация пишется без BOM: файл уходит в экспертизу как есть.
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace,
            OmitXmlDeclaration = false,
        };

        using var writer = new Utf8StringWriter();
        using (var xml = XmlWriter.Create(writer, settings))
            document.Save(xml);

        return writer.ToString();
    }

    /// <summary>Писатель строки в UTF-8: декларация должна получить нужную кодировку.</summary>
    private sealed class Utf8StringWriter : StringWriter
    {
        public Utf8StringWriter() : base(System.Globalization.CultureInfo.InvariantCulture)
        {
        }

        public override Encoding Encoding => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    /// <summary>
    /// Порядок потомков по <c>xs:sequence</c>. Элементы, которых в схеме нет, остаются
    /// в конце: их отсутствие — дело XSD-контура, а не сборки.
    /// </summary>
    private static void Sort(XElement element, CompiledSchema compiled)
    {
        var path = PathOf(element);
        var children = element.Elements().ToArray();

        if (children.Length > 1)
        {
            var ordered = children
                .Select((child, index) => new
                {
                    Child = child,
                    Position = compiled.Position(path, child.Name.LocalName),
                    Index = index,
                })
                .OrderBy(item => item.Position < 0 ? int.MaxValue : item.Position)
                .ThenBy(item => item.Index)
                .ToArray();

            if (!ordered.Select(item => item.Child).SequenceEqual(children))
            {
                // [fix(form-validation)] Сохраняем текстовые узлы mixed="true" элементов при переупорядочивании дочерних XElement.
                var nonElementNodes = element.Nodes().Where(node => node is not XElement).ToArray();
                element.RemoveNodes();

                foreach (var nonElement in nonElementNodes)
                    element.Add(nonElement);

                foreach (var item in ordered)
                    element.Add(item.Child);
            }
        }

        foreach (var child in element.Elements().ToArray())
            Sort(child, compiled);
    }

    /// <summary>Путь элемента в терминах схемы: без пространства имён и индексов.</summary>
    private static string PathOf(XElement element) =>
        string.Concat(element.AncestorsAndSelf().Reverse().Select(node => $"/{node.Name.LocalName}"));

    private static void Add(XElement root, string[] segments, string value, string? targetNamespace)
    {
        var current = root;

        foreach (var segment in segments[..^1])
        {
            var next = current.Element(Name(segment, targetNamespace));

            if (next is null)
            {
                next = new XElement(Name(segment, targetNamespace));
                current.Add(next);
            }

            current = next;
        }

        var leafSegment = segments[^1];
        if (leafSegment.StartsWith('@'))
        {
            current.SetAttributeValue(leafSegment[1..], value);
            return;
        }

        if (string.Equals(leafSegment, "#text", StringComparison.Ordinal))
        {
            current.AddFirst(new XText(value));
            return;
        }

        var leaf = Name(leafSegment, targetNamespace);

        // Повторяющиеся пути (таблицы) дают несколько элементов с одним именем.
        current.Add(new XElement(leaf, value));
    }

    /// <summary>
    /// Значение в виде, который принимает XSD: числа пишутся с точкой и без разделителей
    /// разрядов, флаги — как <c>true</c>/<c>false</c>, даты-время — в ISO 8601.
    /// </summary>
    private static string Normalize(string value, FieldKind kind, string? format = null, string? xmlPath = null)
    {
        if (kind == FieldKind.Date)
        {
            var trimmed = value.Trim();
            // [fix(audit-2026-12-26-v2)] Преобразуем ДД.ММ.ГГГГ в ISO YYYY-MM-DD для XSD xs:date/xs:dateTime.
            if (DateTime.TryParseExact(
                    trimmed,
                    "dd.MM.yyyy",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None,
                    out var ruDate))
                trimmed = ruDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

            if (string.Equals(format, "datetime", StringComparison.OrdinalIgnoreCase)
                || (xmlPath?.EndsWith("/ExportDateTime", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                if (trimmed.Length == 10 && trimmed[4] == '-' && trimmed[7] == '-')
                    return trimmed + "T00:00:00";
                if (trimmed.Length == 16 && trimmed[10] == 'T')
                    return trimmed + ":00";
            }

            return trimmed;
        }

        return kind switch
        {
            FieldKind.Number => decimal
                .TryParse(
                    value.Replace(" ", string.Empty).Replace("\u00A0", string.Empty).Replace(',', '.'),
                    System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var number)
                ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : value,
            FieldKind.Boolean => value.Equals("да", StringComparison.OrdinalIgnoreCase)
                || value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value == "1"
                    ? "true"
                    : value.Equals("нет", StringComparison.OrdinalIgnoreCase)
                      || value.Equals("false", StringComparison.OrdinalIgnoreCase)
                      || value == "0"
                        ? "false"
                        : value,
            _ => value,
        };
    }

    private static string[] PathSegments(string xmlPath) =>
        xmlPath.Trim().Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static XName Name(string localName, string? targetNamespace) =>
        string.IsNullOrWhiteSpace(targetNamespace) ? localName : XName.Get(localName, targetNamespace);
}
