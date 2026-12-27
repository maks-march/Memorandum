using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Memorandum.Application.Common;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents.Xml;

/// <summary>Данные, нужные импорту от версии схемы.</summary>
/// <param name="Code">Код версии.</param>
/// <param name="TargetNamespace">Пространство имён XSD: по нему распознаётся редакция файла.</param>
/// <param name="Fields">Каталог полей с путями в XML.</param>
public sealed record SchemaReading(
    string Code,
    string? TargetNamespace,
    IReadOnlyList<SchemaField> Fields,
    string Kind);

/// <summary>Итог разбора XML: содержимое по разделам и замечания по несопоставленным узлам.</summary>
/// <param name="DataJson">Содержимое документа: JSON каталога полей.</param>
/// <param name="DetectedSchemaCode">Версия схемы, определённая по корню и пространству имён.</param>
/// <param name="ImportedFields">Сколько полей удалось перенести.</param>
/// <param name="Warnings">Что не перенесено: путь в XML и причина.</param>
/// <param name="Error">Ошибка разбора: XML не читается или это не выгрузка схемы.</param>
public sealed record XmlReadResult(
    string DataJson,
    string? DetectedSchemaCode,
    int ImportedFields,
    IReadOnlyList<XmlReadWarning> Warnings,
    string? Error = null,
    bool UnknownVersion = false,
    bool KindAmbiguous = false,
    string? DetectedKind = null)
{
    public bool IsValid => Error is null;
}

/// <summary>Несопоставленный узел XML: путь и причина.</summary>
public sealed record XmlReadWarning(string Path, string Reason);

/// <summary>
/// Чтение XML пояснительной записки в содержимое документа по каталогу полей.
/// </summary>
/// <remarks>
/// XML приходит от пользователя, поэтому читается безопасно: DOCTYPE запрещён, внешние
/// сущности не разрешаются, <c>xsi:schemaLocation</c> игнорируется — файл с диска
/// или из сети не подгружается. Значения берутся только по путям каталога
/// (<c>xmlPath</c>), остальное попадает в замечания и в содержимое не проходит.
/// </remarks>
public static class DocumentXmlReader
{
    public static XmlReadResult Read(
        byte[] content,
        IReadOnlyList<SchemaReading> schemas,
        string? kindHint = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(schemas);

        XDocument document;

        try
        {
            using var stream = new MemoryStream(content);
            using var reader = XmlReader.Create(stream, SafeXml.ReaderSettings());
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException exception)
        {
            return new XmlReadResult("{}", null, 0, [], $"XML не читается: {exception.Message}");
        }

        if (document.Root is not { } root)
            return new XmlReadResult("{}", null, 0, [], "XML без корневого элемента.");

        // Вид документа: из подсказки запроса, иначе — по корню файла.
        var matches = Match(schemas, root, kindHint);

        if (matches.Count > 1)
            return new XmlReadResult(
                "{}",
                null,
                0,
                [],
                $"Не удалось определить вид документа: {string.Join(" и ", matches.Select(item => item.Code))} " +
                $"подходит для нескольких видов ({string.Join(", ", matches.Select(item => item.Kind))}). " +
                "Укажите вид параметром kind.",
                KindAmbiguous: true);

        var schema = matches.FirstOrDefault();

        if (schema is null)
            return new XmlReadResult(
                "{}",
                null,
                0,
                [],
                $"Версия схемы не распознана по пространству имён «{root.Name.NamespaceName}»: " +
                "в сервисе нет редакции с такой схемой.",
                UnknownVersion: true);

        var sections = new Dictionary<string, Dictionary<string, object?>>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<XmlReadWarning>();
        var imported = 0;

        // [fix(form-validation)] Если поля каталога имеют совпадающие с XmlPath вложенные пути (XSD-схемы),
        // читаем XML рекурсивно с сохранением массивов объектов для повторяющихся сложных блоков (MainTEI[], ObjectPart[], Resource[] и др.).
        var fieldsWithPath = new List<SchemaField>();
        foreach (var field in schema.Fields.OrderBy(field => field.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(field.XmlPath))
            {
                warnings.Add(new XmlReadWarning(field.FieldId, "У поля нет пути в XML: значение не переносится."));
                continue;
            }
            fieldsWithPath.Add(field);
        }

        var pathLookup = fieldsWithPath
            .GroupBy(f => NormalizePathWithAttrs(f.XmlPath!), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var treeFields = fieldsWithPath.Where(f => PathMatchesFieldId(f)).ToArray();
        var handledFieldIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (treeFields.Length > 0)
        {
            // [fix(audit-2026-12-26-v2)] Предвычисляем множества родительских путей O(1) вместо сканирования Keys.Any(...) на каждом узле XML.
            var allAncestors = BuildAncestorSet(pathLookup.Keys);
            var treeSections = treeFields
                .Select(f => f.Section)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var secCode in treeSections)
            {
                // [fix(audit-2026-12-26)] Защита от дублирующихся XmlPath в каталоге (GroupBy вместо ToDictionary)
                // и сбор warnings для нераспознанных непустых узлов/атрибутов.
                var secFields = treeFields
                    .Where(f => string.Equals(f.Section, secCode, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(f => NormalizePathWithAttrs(f.XmlPath!), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                var secAncestors = BuildAncestorSet(secFields.Keys);

                var built = ReadElementTree(root, "/" + root.Name.LocalName, secFields, secAncestors, pathLookup, allAncestors, warnings, ref imported, handledFieldIds);
                if (built is Dictionary<string, object?> map && map.Count > 0)
                {
                    sections[secCode] = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                    {
                        [root.Name.LocalName] = map,
                    };
                }
            }
        }

        // Запасной проход для плоских каталогов (где FieldId не повторяет сегменты XmlPath).
        foreach (var field in fieldsWithPath)
        {
            if (handledFieldIds.Contains(field.FieldId))
                continue;

            var values = FindAll(root, field.XmlPath!)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .ToArray();

            if (values.Length == 0)
                continue;

            Add(sections, field, values);
            imported++;
        }

        return new XmlReadResult(
            JsonSerializer.Serialize(sections),
            schema.Code,
            imported,
            warnings,
            DetectedKind: schema.Kind);
    }

    private static string NormalizePathWithAttrs(string path) =>
        "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static bool PathMatchesFieldId(SchemaField field)
    {
        var xmlSegs = field.XmlPath!.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (xmlSegs.Length < 2)
            return false;

        // [fix(form-validation)] Поля глубже 100 символов усекаются в SchemaFieldCatalog с суффиксом «~N»
        // (например ObjectAddress.Territo~101), но их XmlPath совпадает с деревом XML — не допускаем,
        // чтобы запасной плоский проход перезаписывал массивы повторяющихся блоков вроде ObjectPart[].
        var canonicalDotted = string.Join('.', xmlSegs);
        if (string.Equals(field.FieldId, canonicalDotted, StringComparison.OrdinalIgnoreCase))
            return true;

        var tilde = field.FieldId.IndexOf('~', StringComparison.Ordinal);
        if (tilde > 0)
        {
            var prefix = field.FieldId[..tilde];
            if (canonicalDotted.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        var idSegs = field.FieldId.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (idSegs.Length != xmlSegs.Length)
            return false;

        for (var i = 0; i < xmlSegs.Length; i++)
        {
            var x = xmlSegs[i].TrimStart('@');
            var id = idSegs[i].TrimStart('@');
            if (!string.Equals(x, id, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static HashSet<string> BuildAncestorSet(IEnumerable<string> paths)
    {
        var ancestors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var idx = path.LastIndexOf('/');
            while (idx > 0)
            {
                ancestors.Add(path[..idx]);
                idx = path.LastIndexOf('/', idx - 1);
            }
        }
        return ancestors;
    }

    private static object? ReadElementTree(
        XElement element,
        string currentPath,
        IReadOnlyDictionary<string, SchemaField> fieldsByPath,
        HashSet<string> sectionAncestors,
        IReadOnlyDictionary<string, SchemaField> allSchemaFieldsByPath,
        HashSet<string> allSchemaAncestors,
        List<XmlReadWarning> warnings,
        ref int imported,
        HashSet<string> handledFieldIds)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        var xsiNamespace = XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance");
        foreach (var attr in element.Attributes())
        {
            if (attr.IsNamespaceDeclaration || attr.Name.Namespace == xsiNamespace)
                continue;
            var attrPath = $"{currentPath}/@{attr.Name.LocalName}";
            if (!fieldsByPath.TryGetValue(attrPath, out var attrField))
            {
                if (!string.IsNullOrWhiteSpace(attr.Value)
                    && !allSchemaFieldsByPath.ContainsKey(attrPath)
                    && warnings.Count < 100
                    && warnings.All(w => !string.Equals(w.Path, attrPath, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add(new XmlReadWarning(attrPath, "Атрибут отсутствует в каталоге выбранной версии схемы и не перенесён."));
                }
                continue;
            }

            var text = attr.Value.Trim();
            if (text.Length == 0)
                continue;

            result["@" + attr.Name.LocalName] = ConvertValue(text, attrField.Kind);
            if (handledFieldIds.Add(attrField.FieldId))
                imported++;
        }

        // [fix(form-validation)] Поддержка mixed="true" и simpleContent с атрибутами (#text):
        // читаем прямой текст элемента отдельно от дочерних узлов (например, Text + GUID или Cell + @align + GUID).
        var directText = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
        if (directText.Length > 0 && fieldsByPath.TryGetValue($"{currentPath}/#text", out var mixedField))
        {
            result["#text"] = ConvertValue(directText, mixedField.Kind);
            if (handledFieldIds.Add(mixedField.FieldId))
                imported++;
        }

        var childGroups = element.Elements()
            .GroupBy(e => e.Name.LocalName, StringComparer.OrdinalIgnoreCase);

        foreach (var group in childGroups)
        {
            var childName = group.Key;
            var childPath = $"{currentPath}/{childName}";
            var items = group.ToArray();

            if (fieldsByPath.TryGetValue(childPath, out var leafField) && !items.Any(e => e.HasElements))
            {
                var converted = items
                    .Select(e => e.Value.Trim())
                    .Where(v => v.Length > 0)
                    .Select(v => ConvertValue(v, leafField.Kind))
                    .ToArray();

                if (converted.Length == 0)
                    continue;

                result[childName] = converted.Length > 1 ? converted : converted[0];
                if (handledFieldIds.Add(leafField.FieldId))
                    imported++;
                continue;
            }

            var hasDescendantFields = sectionAncestors.Contains(childPath);
            if (!hasDescendantFields)
            {
                var knownElsewhere = allSchemaFieldsByPath.ContainsKey(childPath)
                    || allSchemaAncestors.Contains(childPath);
                if (!knownElsewhere
                    && items.Any(e => !string.IsNullOrWhiteSpace(e.Value) || e.HasElements)
                    && warnings.Count < 100
                    && warnings.All(w => !string.Equals(w.Path, childPath, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add(new XmlReadWarning(childPath, "Элемент отсутствует в каталоге выбранной версии схемы и не перенесён."));
                }
                continue;
            }

            var nestedItems = new List<Dictionary<string, object?>>();
            foreach (var childEl in items)
            {
                var nested = ReadElementTree(childEl, childPath, fieldsByPath, sectionAncestors, allSchemaFieldsByPath, allSchemaAncestors, warnings, ref imported, handledFieldIds);
                if (nested is Dictionary<string, object?> dict && dict.Count > 0)
                    nestedItems.Add(dict);
            }

            if (nestedItems.Count == 0)
                continue;

            result[childName] = nestedItems.Count > 1 ? nestedItems : nestedItems[0];
        }

        return result;
    }

    private static object ConvertValue(string value, FieldKind kind) => kind switch
    {
        FieldKind.Number when decimal.TryParse(
            value.Replace(" ", string.Empty).Replace(',', '.'),
            System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture,
            out var number) => number,
        FieldKind.Boolean when bool.TryParse(value, out var flag) => flag,
        _ => value,
    };

    /// <summary>
    /// Версии по пространству имён корня: у заключения и пояснительной записки оно может
    /// совпадать, поэтому вид сужает поиск, а неоднозначность возвращается вызывающему.
    /// </summary>
    private static IReadOnlyList<SchemaReading> Match(
        IReadOnlyList<SchemaReading> schemas,
        XElement root,
        string? kindHint)
    {
        var candidates = schemas
            .Where(schema => string.IsNullOrWhiteSpace(kindHint)
                             || string.Equals(schema.Kind, kindHint, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        // 1) Root QName local name is the strongest stable discriminator, including
        // official no-targetNamespace schema packages.
        var byRoot = candidates.Where(schema => string.Equals(
            RootName(schema), root.Name.LocalName, StringComparison.OrdinalIgnoreCase)).ToArray();
        // [fix(audit-2026-12-26-v2)] Если у входящего XML задан непустой namespace, не сопоставляем его со схемой другого namespace
        // даже при единственном кандидате по имени корня.
        if (byRoot.Length == 1)
        {
            if (!string.IsNullOrEmpty(root.Name.NamespaceName)
                && !string.Equals(byRoot[0].TargetNamespace ?? string.Empty, root.Name.NamespaceName, StringComparison.Ordinal))
                return [];
            return byRoot;
        }
        if (byRoot.Length > 1)
        {
            var sameNamespace = byRoot.Where(schema => string.Equals(
                schema.TargetNamespace ?? string.Empty, root.Name.NamespaceName, StringComparison.Ordinal)).ToArray();
            if (sameNamespace.Length > 0) byRoot = sameNamespace;
            else if (!string.IsNullOrEmpty(root.Name.NamespaceName)) return [];
            if (byRoot.Length == 1) return byRoot;

            // [fix(audit-2026-12-26)] Различаем версии одного корня (например 01.05 и 01.07 или 4.01 и 4.02)
            // по <Meta><File><Version>, атрибуту @SchemaVersion или xsi:noNamespaceSchemaLocation.
            var versionHints = ExtractVersionHints(root);
            if (versionHints.Length > 0)
            {
                var byVersion = byRoot.Where(schema =>
                    versionHints.Any(h =>
                        string.Equals(schema.Code, h, StringComparison.OrdinalIgnoreCase)
                        || h.Contains(schema.Code, StringComparison.OrdinalIgnoreCase)
                        || h.Contains(schema.Code.Replace('.', '_'), StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
                if (byVersion.Length == 1) return byVersion;
                if (byVersion.Length > 1) byRoot = byVersion;
            }

            // Если остались кандидаты одного вида — выбираем с наибольшим числом совпавших путей XML (включая @атрибуты).
            var rootPaths = ElementPaths(root).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var scored = byRoot.Select(schema => new
            {
                Schema = schema,
                Count = schema.Fields.Count(field => field.XmlPath is { Length: > 0 } path
                    && rootPaths.Contains(NormalizePathWithAttrs(path))),
            }).ToArray();
            var bestCount = scored.Max(item => item.Count);
            if (bestCount > 0)
            {
                var winners = scored.Where(item => item.Count == bestCount).Select(item => item.Schema).ToArray();
                return winners;
            }

            return byRoot;
        }

        // 2) A non-empty targetNamespace is a useful discriminator. An empty
        // namespace is not evidence of a version: many legacy XSDs omit it, so
        // matching it blindly makes an unsupported XML look ambiguous.
        if (!string.IsNullOrEmpty(root.Name.NamespaceName))
        {
            var byNamespace = candidates.Where(schema => string.Equals(
                schema.TargetNamespace, root.Name.NamespaceName, StringComparison.Ordinal)).ToArray();
            if (byNamespace.Length > 0) return byNamespace;
        }

        // 3) Fallback for renamed roots: require at least half the catalog paths.
        var paths = ElementPaths(root).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var thresholdMatches = candidates.Select(schema => new
        {
            Schema = schema,
            Count = schema.Fields.Count(field => field.XmlPath is { Length: > 0 } path
                && paths.Contains(NormalizePathWithAttrs(path))),
        }).Where(item => item.Schema.Fields.Count > 0
                         && item.Count * 2 >= item.Schema.Fields.Count)
          .ToArray();
        if (thresholdMatches.Length == 0) return [];
        var max = thresholdMatches.Max(item => item.Count);
        return thresholdMatches.Where(item => item.Count == max).Select(item => item.Schema).ToArray();
    }

    private static string[] ExtractVersionHints(XElement root)
    {
        var hints = new List<string>();
        var schemaVer = root.Attributes()
            .FirstOrDefault(a => string.Equals(a.Name.LocalName, "SchemaVersion", StringComparison.OrdinalIgnoreCase))
            ?.Value.Trim();
        if (!string.IsNullOrWhiteSpace(schemaVer))
            hints.Add(schemaVer);

        var xsiNs = XNamespace.Get("http://www.w3.org/2001/XMLSchema-instance");
        var loc = root.Attribute(xsiNs + "noNamespaceSchemaLocation")?.Value.Trim()
                  ?? root.Attribute(xsiNs + "schemaLocation")?.Value.Trim();
        if (!string.IsNullOrWhiteSpace(loc))
            hints.Add(loc);

        var metaVer = root.Elements()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, "Meta", StringComparison.OrdinalIgnoreCase))
            ?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "File", StringComparison.OrdinalIgnoreCase))
            ?.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "Version", StringComparison.OrdinalIgnoreCase))
            ?.Value.Trim();
        if (!string.IsNullOrWhiteSpace(metaVer))
            hints.Add(metaVer);

        return hints.ToArray();
    }

    private static string RootName(SchemaReading schema) =>
        schema.Fields.Select(field => field.XmlPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path))
            ?.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;

    private static string NormalizePath(string path) =>
        "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(segment => segment.TrimStart('@')));

    private static IEnumerable<string> ElementPaths(XElement root)
    {
        foreach (var element in root.DescendantsAndSelf())
        {
            var path = "/" + string.Join('/', element.AncestorsAndSelf().Reverse().Select(node => node.Name.LocalName));
            yield return path;
            foreach (var attribute in element.Attributes())
                yield return path + "/@" + attribute.Name.LocalName;
        }
    }

    /// <summary>Все узлы по пути, включая атрибуты и повторяющиеся одноимённые элементы.</summary>
    private static IReadOnlyList<string> FindAll(XElement root, string xmlPath)
    {
        var segments = xmlPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0) return [];
        IEnumerable<XElement> current = [root];
        foreach (var segment in segments.Skip(1))
        {
            if (segment.StartsWith('@'))
                return current.SelectMany(element => element.Attributes()
                    .Where(attribute => string.Equals(attribute.Name.LocalName, segment[1..], StringComparison.OrdinalIgnoreCase))
                    .Select(attribute => attribute.Value)).ToArray();

            current = current.SelectMany(element => element.Elements()
                .Where(child => string.Equals(child.Name.LocalName, segment, StringComparison.OrdinalIgnoreCase)));
        }
        return current.Select(element => element.Value).ToArray();
    }

    /// <summary>Значение поля в раздел: раздел задаётся каталогом, а не путём в XML.</summary>
    private static void Add(
        Dictionary<string, Dictionary<string, object?>> sections,
        SchemaField field,
        IReadOnlyList<string> values)
    {
        if (!sections.TryGetValue(field.Section, out var section))
        {
            section = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            sections[field.Section] = section;
        }

        object ConvertValue(string value) => field.Kind switch
        {
            FieldKind.Number when decimal.TryParse(
                value.Replace(" ", string.Empty).Replace(',', '.'),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number) => number,
            FieldKind.Boolean when bool.TryParse(value, out var flag) => flag,
            _ => value,
        };

        var converted = values.Select(ConvertValue).ToArray();
        object value = converted.Length > 1 ? converted : converted[0];
        SetNested(section, field.FieldId.Split('.', StringSplitOptions.RemoveEmptyEntries), value);
    }

    private static void SetNested(Dictionary<string, object?> target, string[] path, object value)
    {
        if (path.Length == 0) return;
        var current = target;
        for (var index = 0; index < path.Length - 1; index++)
        {
            if (!current.TryGetValue(path[index], out var child) || child is not Dictionary<string, object?> nested)
            {
                nested = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                current[path[index]] = nested;
            }
            current = nested;
        }
        current[path[^1]] = value;
    }
}
