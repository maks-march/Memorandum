using System.Text.Json;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>
/// Значения полей документа: поиск по содержимому раздела и признак заполненности.
/// </summary>
/// <remarks>
/// Общие для прогресса заполнения и проверки документа: обе операции должны
/// одинаково понимать, что поле заполнено, иначе счётчик и замечания расходятся.
/// Идентификатор поля в каталоге — «раздел.поле» (<c>tep.area</c>), а внутри раздела
/// значение лежит по короткому имени (<c>area</c>), поэтому проверяются оба написания
/// и вложенный путь: редактор может писать поле и в подобъект.
/// </remarks>
internal static class DocumentFields
{
    /// <summary>Содержимое по разделам: ключ — код раздела.</summary>
    public static Dictionary<string, JsonElement> Sections(string? dataJson)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(dataJson))
            return result;

        try
        {
            using var document = JsonDocument.Parse(dataJson);

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return result;

            foreach (var property in document.RootElement.EnumerateObject())
            {
                // [fix(versions-schema-xsd)] Пропускаем служебный ключ метаданных __meta.
                if (string.Equals(property.Name, Domain.Documents.DocumentData.MetaKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                result[property.Name] = property.Value.Clone();
            }
        }
        catch (JsonException)
        {
            // Некорректный JSON в базе не должен ломать карточку: разделов просто нет.
        }

        return result;
    }

    /// <summary>
    /// [fix(form-validation)] Канонический путь поля: при усечении FieldId до 100 символов («~N»)
    /// восстанавливает полный точечный путь из XmlPath, чтобы чтение JSON и импорт XML совпадали.
    /// </summary>
    public static string CanonicalFieldId(SchemaField field) =>
        field.FieldId.Contains('~', StringComparison.Ordinal) && field.XmlPath is { Length: > 0 } xp
            ? string.Join('.', xp.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            : field.FieldId;

    /// <summary>Поле заполнено: значение есть и оно не пустое (с поддержкой массивов повторяющихся блоков).</summary>
    public static bool HasValue(JsonElement? section, string sectionCode, string fieldId) =>
        TryGetValues(section, sectionCode, fieldId, out _);

    /// <summary>[fix(form-validation)] Проверка заполненности поля с учётом полного XmlPath при усечённом FieldId.</summary>
    public static bool HasValue(JsonElement? section, string sectionCode, SchemaField field) =>
        TryGetValues(section, sectionCode, field, out _);

    /// <summary>[fix(form-validation)] Значения поля с учётом полного XmlPath при усечённом FieldId.</summary>
    public static bool TryGetValues(
        JsonElement? section,
        string sectionCode,
        SchemaField field,
        out IReadOnlyList<string> values)
    {
        var canonical = CanonicalFieldId(field);
        if (TryGetValues(section, sectionCode, canonical, out values))
            return true;

        return !string.Equals(canonical, field.FieldId, StringComparison.OrdinalIgnoreCase)
               && TryGetValues(section, sectionCode, field.FieldId, out values);
    }

    /// <summary>[fix(form-validation)] Первое значение поля текстом с учётом полного XmlPath.</summary>
    public static bool TryGetText(JsonElement? section, string sectionCode, SchemaField field, out string text)
    {
        if (TryGetValues(section, sectionCode, field, out var values) && values.Count > 0)
        {
            text = values[0];
            return true;
        }

        text = string.Empty;
        return false;
    }

    /// <summary>Пути, по которым ищется значение: полный, короткий и вложенный.</summary>
    public static IEnumerable<string> FieldPaths(string sectionCode, string fieldId)
    {
        yield return fieldId;

        var prefix = sectionCode + ".";

        if (fieldId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            yield return fieldId[prefix.Length..];
        else
        {
            // [fix(audit-2026-12-26-v2)] Для кириллических/подчёркнутых корней (например «Документ.ТЭП.Площадь» в разделе «dokument»)
            // пробуем путь без корневого префикса, аналогично DocumentXmlBuilder.
            var firstDot = fieldId.IndexOf('.');
            if (firstDot > 0 && firstDot < fieldId.Length - 1)
                yield return fieldId[(firstDot + 1)..];
        }

        // [fix(audit-2026-12-26-v2)] Фолбэк на голое имя листа ограничиваем плоскими 2-сегментными путями (например tep.area -> area),
        // чтобы глубокие вложенные поля (ObjectPart.Name) не наследовали чужое корневое поле Name.
        var first = fieldId.IndexOf('.');
        var dot = fieldId.LastIndexOf('.');

        if (dot > 0 && dot == first && dot < fieldId.Length - 1)
            yield return fieldId[(dot + 1)..];
    }

    /// <summary>Поле в виде одного значения или массива строк для повторяющихся XSD-элементов и массивов объектов.</summary>
    public static bool TryGetValues(
        JsonElement? section,
        string sectionCode,
        string fieldId,
        out IReadOnlyList<string> values)
    {
        values = [];
        if (section is not { ValueKind: JsonValueKind.Object } data)
            return false;

        // [fix(form-validation)] Поддержка массивов объектов на любом уровне вложенного пути
        // (например MainTEI[].Name, ObjectParts.ObjectPart[].ObjectName, Resources.Resource[].Name).
        foreach (var path in FieldPaths(sectionCode, fieldId))
        {
            var collected = new List<string>();
            CollectPathValues(data, path.Split('.'), 0, collected);
            if (collected.Count > 0)
            {
                values = collected;
                return true;
            }
        }

        return false;
    }

    private static void CollectPathValues(JsonElement current, string[] parts, int index, List<string> target)
    {
        if (index >= parts.Length)
        {
            if (!IsFilled(current))
                return;

            if (current.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in current.EnumerateArray())
                {
                    if (!IsFilled(item) || item.ValueKind == JsonValueKind.Object)
                        continue;
                    var text = item.ValueKind == JsonValueKind.String ? item.GetString()!.Trim() : item.GetRawText();
                    if (!string.IsNullOrWhiteSpace(text))
                        target.Add(text);
                }
                return;
            }

            if (current.ValueKind != JsonValueKind.Object)
            {
                var text = current.ValueKind == JsonValueKind.String ? current.GetString()!.Trim() : current.GetRawText();
                if (!string.IsNullOrWhiteSpace(text))
                    target.Add(text);
            }
            return;
        }

        if (current.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in current.EnumerateArray())
                CollectPathValues(item, parts, index, target);
            return;
        }

        if (current.ValueKind != JsonValueKind.Object)
            return;

        if (TryGetPropertyIgnoreCase(current, parts[index], out var next))
            CollectPathValues(next, parts, index + 1, target);
    }

    /// <summary>Значение по пути «группа.поле»: промежуточные узлы — объекты.</summary>
    public static bool TryGet(JsonElement data, string path, out JsonElement value)
    {
        value = default;
        var current = data;

        foreach (var part in path.Split('.'))
        {
            if (current.ValueKind != JsonValueKind.Object || !TryGetPropertyIgnoreCase(current, part, out current))
                return false;
        }

        value = current;
        return true;
    }

    internal static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
            return true;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Все экземпляры (объекты) контейнера по пути «группа.подгруппа»: возвращает 0..N элементов
    /// для повторяющихся массивов или [obj] для одиночного объекта.
    /// </summary>
    public static IReadOnlyList<JsonElement> GetContainerInstances(
        JsonElement? section,
        string sectionCode,
        string containerPath)
    {
        if (section is not { ValueKind: JsonValueKind.Object } data)
            return [];

        var stripped = containerPath;
        var prefix = sectionCode + ".";
        var strippedSectionPrefix = false;
        if (stripped.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            stripped = stripped[prefix.Length..];
            strippedSectionPrefix = true;
        }

        var effectiveData = UnwrapSectionRoot(data, sectionCode);
        var parts = stripped.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<JsonElement>();
        CollectContainers(effectiveData, parts, 0, list);

        // [fix(audit-2026-12-26-v2)] Для кириллических/подчёркнутых корней (когда код раздела != имени корневого XML-элемента)
        // если корневой сегмент уже развёрнут в объекте раздела, пробуем путь без parts[0].
        if (list.Count == 0 && !strippedSectionPrefix && parts.Length > 1
            && !TryGetPropertyIgnoreCase(effectiveData, parts[0], out _))
        {
            CollectContainers(effectiveData, parts[1..], 0, list);
        }

        return list;
    }

    internal static JsonElement UnwrapSectionRoot(JsonElement data, string sectionCode)
    {
        if (data.ValueKind == JsonValueKind.Object
            && TryGetPropertyIgnoreCase(data, sectionCode, out var inner)
            && inner.ValueKind == JsonValueKind.Object)
            return inner;

        return data;
    }

    private static void CollectContainers(JsonElement current, string[] parts, int index, List<JsonElement> target)
    {
        if (index >= parts.Length)
        {
            if (current.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in current.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                        target.Add(item);
                }
            }
            else if (current.ValueKind == JsonValueKind.Object)
            {
                target.Add(current);
            }
            return;
        }

        if (current.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in current.EnumerateArray())
                CollectContainers(item, parts, index, target);
            return;
        }

        if (current.ValueKind == JsonValueKind.Object && TryGetPropertyIgnoreCase(current, parts[index], out var next))
            CollectContainers(next, parts, index + 1, target);
    }

    /// <summary>Проверяет, есть ли внутри JSON-узла хоть одно заполненное скалярное значение.</summary>
    public static bool HasAnyScalarValue(JsonElement node) => node.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => false,
        JsonValueKind.String => !string.IsNullOrWhiteSpace(node.GetString()),
        JsonValueKind.Array => node.EnumerateArray().Any(HasAnyScalarValue),
        JsonValueKind.Object => node.EnumerateObject().Any(prop => HasAnyScalarValue(prop.Value)),
        _ => true,
    };

    /// <summary>Заполненным считается непустое значение любого типа.</summary>
    public static bool IsFilled(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => false,
        JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
        JsonValueKind.Array => value.GetArrayLength() > 0,
        JsonValueKind.Object => value.EnumerateObject().Any(),
        _ => true,
    };

    /// <summary>Значение поля для показа: пустая строка, если поля нет в содержимом.</summary>
    public static string Text(JsonElement? section, string sectionCode, string fieldId) =>
        TryGetText(section, sectionCode, fieldId, out var text) ? text : string.Empty;

    /// <summary>
    /// Значение поля непустым текстом: числа и флаги тоже нужно проверять по формату,
    /// поэтому они приводятся к строке без кавычек JSON.
    /// </summary>
    public static bool TryGetText(
        JsonElement? section,
        string sectionCode,
        string fieldId,
        out string text)
    {
        if (TryGetValues(section, sectionCode, fieldId, out var values) && values.Count > 0)
        {
            text = values.Count == 1 ? values[0] : string.Join("; ", values);
            return true;
        }

        text = string.Empty;
        return false;
    }
}

/// <summary>
/// [fix(form-validation)] Универсальное разрешение активных веток <c>xs:choice</c> по метаданным
/// <see cref="CompiledSchema.ChoiceSpecs"/> без хардкода имён элементов конкретной схемы.
/// Для choice-группы, чьи ветки совпадают с доменным <see cref="ObjectKind"/>
/// (<c>NonIndustrialObject</c> / <c>IndustrialObject</c> / <c>LinearObject</c>), активная ветка
/// синхронизируется с типом объекта документа; для остальных одиночных <c>xs:choice</c>
/// (например, <c>Owner</c> → <c>Organization</c> / <c>ForeignOrganization</c> или произвольный choice новой XSD)
/// активная ветка определяется по заполненным данным JSON.
/// </summary>
internal static class ObjectDescriptionScope
{
    public static string BranchName(ObjectKind kind) => kind switch
    {
        ObjectKind.Industrial => "IndustrialObject",
        ObjectKind.Linear => "LinearObject",
        _ => "NonIndustrialObject",
    };

    public static ObjectKind? ParseBranchKind(string? branch) => branch?.ToLowerInvariant() switch
    {
        "industrialobject" => ObjectKind.Industrial,
        "linearobject" => ObjectKind.Linear,
        "nonindustrialobject" => ObjectKind.NonIndustrial,
        _ => null,
    };

    /// <summary>Определяет, что группа xs:choice соответствует выбору доменного типа объекта (ObjectKind).</summary>
    public static bool IsObjectKindChoice(SchemaChoiceGroup group) =>
        !group.Repeatable
        && group.Branches.Count >= 2
        && group.Branches.All(branch =>
            branch.Elements.Count == 1
            && ParseBranchKind(branch.Elements[0]) is not null);

    public static string? BranchOfField(SchemaField field) =>
        BranchOfPath(field.XmlPath) ?? BranchOfPath(field.FieldId);

    public static string? BranchOfPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var segments = path.Contains('/')
            ? path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var seg in segments)
        {
            if (ParseBranchKind(seg) is not null)
                return seg;
        }

        return null;
    }

    public static string ResolveActiveBranch(ObjectKind? objectKind, JsonElement? sectionData)
    {
        if (objectKind is { } explicitKind)
            return BranchName(explicitKind);

        if (sectionData is { ValueKind: JsonValueKind.Object } data)
        {
            // [fix(audit-2026-12-26-v2)] Ищем ObjectDescription без хардкода имени корня "Construction":
            // сначала прямо в объекте раздела, затем внутри обёрнутого корневого узла.
            JsonElement effective = data;
            if (!DocumentFields.TryGet(effective, "ObjectDescription", out _))
            {
                foreach (var prop in data.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Object
                        && DocumentFields.TryGet(prop.Value, "ObjectDescription", out _))
                    {
                        effective = prop.Value;
                        break;
                    }
                }
            }

            if (DocumentFields.TryGet(effective, "ObjectDescription", out var objDesc)
                && objDesc.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in objDesc.EnumerateObject())
                {
                    if (ParseBranchKind(prop.Name) is not null && DocumentFields.HasAnyScalarValue(prop.Value))
                        return prop.Name;
                }
            }
        }

        return BranchName(ObjectKind.NonIndustrial);
    }

    public static bool IsInactiveBranch(
        SchemaField field,
        ObjectKind? objectKind,
        JsonElement? sectionData = null,
        CompiledSchema? compiled = null,
        string? sectionCode = null)
    {
        var xmlPath = field.XmlPath;
        if (compiled is { ChoiceSpecs.Count: > 0 } && !string.IsNullOrWhiteSpace(xmlPath))
            return IsInactivePath(xmlPath, compiled, objectKind, sectionData, sectionCode ?? field.Section);

        var branch = BranchOfField(field);
        if (branch is null)
            return false;

        var active = ResolveActiveBranch(objectKind, sectionData);
        return !string.Equals(branch, active, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Проверяет, лежит ли путь <paramref name="xmlPath"/> в неактивной ветке любого одиночного <c>xs:choice</c>.
    /// </summary>
    public static bool IsInactivePath(
        string xmlPath,
        CompiledSchema compiled,
        ObjectKind? objectKind,
        JsonElement? sectionData,
        string? sectionCode)
    {
        var normalized = "/" + xmlPath.Trim().Trim('/');

        foreach (var group in compiled.ChoiceSpecs)
        {
            if (group.Repeatable)
                continue;

            var parentPrefix = "/" + group.ParentPath.Trim().Trim('/') + "/";
            if (!normalized.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var remainder = normalized[parentPrefix.Length..];
            var slash = remainder.IndexOf('/');
            var directChild = slash >= 0 ? remainder[..slash] : remainder;
            if (directChild.Length == 0 || directChild.StartsWith('@') || directChild == "#text")
                continue;

            var ownerBranch = group.Branches.FirstOrDefault(b =>
                b.Elements.Any(el => string.Equals(el, directChild, StringComparison.OrdinalIgnoreCase)));
            if (ownerBranch is null)
                continue;

            if (IsObjectKindChoice(group))
            {
                var activeName = ResolveActiveBranch(objectKind, sectionData);
                if (!ownerBranch.Elements.Any(el => string.Equals(el, activeName, StringComparison.OrdinalIgnoreCase)))
                    return true;
                continue;
            }

            // Для остальных одиночных xs:choice (Owner и произвольные choice других XSD):
            // ветка неактивна, если она пуста во всех экземплярах родителя, а другая ветка того же choice заполнена.
            if (sectionData is { ValueKind: JsonValueKind.Object } data)
            {
                var containerDotPath = group.ParentPath.Trim('/').Replace('/', '.');
                var instances = DocumentFields.GetContainerInstances(data, sectionCode ?? string.Empty, containerDotPath);
                if (instances.Count == 0)
                    continue;

                var ownerFilled = false;
                var otherFilled = false;

                foreach (var inst in instances)
                {
                    foreach (var branch in group.Branches)
                    {
                        var branchHasData = branch.Elements.Any(el =>
                            DocumentFields.TryGetPropertyIgnoreCase(inst, el, out var childVal)
                            && DocumentFields.HasAnyScalarValue(childVal));
                        if (!branchHasData)
                            continue;

                        if (ReferenceEquals(branch, ownerBranch))
                            ownerFilled = true;
                        else
                            otherFilled = true;
                    }
                }

                if (!ownerFilled && otherFilled)
                    return true;
            }
        }

        return false;
    }
}
