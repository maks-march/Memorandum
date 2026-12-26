using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memorandum.Domain.Documents;

/// <summary>Содержимое документа как JSON по разделам.</summary>
/// <remarks>
/// Хранится одной колонкой <c>jsonb</c>: структуру полей задаёт манифест версии схемы,
/// поэтому БД не знает про конкретные поля. Ключ верхнего уровня — код раздела.
/// </remarks>
public static class DocumentData
{
    /// <summary>
    /// [fix(versions-schema-xsd)] Служебный ключ метаданных в JSONB (активная версия документа и код схемы снимка).
    /// Позволяет хранить привязку схемы к каждой версии и текущую выбранную версию без миграций БД.
    /// </summary>
    public const string MetaKey = "__meta";

    /// <summary>Кириллица пишется как есть: содержимое читают люди и диффят по нему.</summary>
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Содержимое раздела; <c>null</c>, если раздел не заполнялся.</summary>
    public static string? Section(string? dataJson, DocumentSectionCode section) =>
        Section(dataJson, DocumentSections.ToCode(section));

    /// <summary>
    /// Содержимое раздела по коду: ключом служит код из манифеста версии, поэтому
    /// разделы второго вида документа работают без правок хранилища.
    /// </summary>
    public static string? Section(string? dataJson, string code)
    {
        if (string.Equals(code, MetaKey, StringComparison.OrdinalIgnoreCase))
            return null;

        var root = Parse(dataJson);

        // [fix(audit-2026-12-26)] Регистронезависимый поиск ключа раздела (в согласии с DocumentFields.Sections).
        var key = FindKeyIgnoreCase(root, code);
        return key is not null && root[key] is { } node
            ? node.ToJsonString(Options)
            : null;
    }

    /// <summary>Заменяет содержимое раздела, не трогая остальные.</summary>
    public static string WithSection(string? dataJson, DocumentSectionCode section, string? sectionJson) =>
        WithSection(dataJson, DocumentSections.ToCode(section), sectionJson);

    /// <summary>Заменяет содержимое раздела по коду из манифеста.</summary>
    public static string WithSection(string? dataJson, string code, string? sectionJson)
    {
        // [fix(audit-2026-12-26)] Запрещаем перезапись служебного ключа __meta через публичный метод раздела.
        if (string.Equals(code, MetaKey, StringComparison.OrdinalIgnoreCase))
            throw new Common.ValidationException(
                Common.ErrorCodes.InvalidFormat,
                $"Код раздела «{code}» зарезервирован системой.");

        var root = Parse(dataJson);
        var existingKey = FindKeyIgnoreCase(root, code);

        if (string.IsNullOrWhiteSpace(sectionJson))
        {
            if (existingKey is not null)
                root.Remove(existingKey);
            else
                root.Remove(code);
            return root.ToJsonString(Options);
        }

        try
        {
            var parsed = JsonNode.Parse(sectionJson);
            if (existingKey is not null && !string.Equals(existingKey, code, StringComparison.Ordinal))
                root.Remove(existingKey);
            root[code] = parsed;
        }
        catch (JsonException exception)
        {
            throw new Common.ValidationException(
                Common.ErrorCodes.InvalidFormat,
                $"Содержимое раздела «{code}» должно быть корректным JSON: {exception.Message}");
        }

        return root.ToJsonString(Options);
    }

    /// <summary>[fix(versions-schema-xsd)] Возвращает JSON содержимого без служебного блока <c>__meta</c>.</summary>
    public static string StripMeta(string? dataJson)
    {
        var root = Parse(dataJson);
        var metaKey = FindKeyIgnoreCase(root, MetaKey);
        if (metaKey is not null)
            root.Remove(metaKey);
        return root.ToJsonString(Options);
    }

    /// <summary>[fix(versions-schema-xsd)] Номер выбранной (текущей) версии документа из <c>__meta.activeVersion</c>.</summary>
    public static int? GetActiveVersionNumber(string? dataJson)
    {
        var root = Parse(dataJson);
        if (root[MetaKey] is not JsonObject meta || meta["activeVersion"] is not JsonValue value)
            return null;

        // [fix(audit-2026-12-26)] Безопасное чтение числа без InvalidOperationException при неверном типе в JSONB.
        if (value.TryGetValue<int>(out var intVal))
            return intVal > 0 ? intVal : null;
        if (value.TryGetValue<string>(out var strVal) && int.TryParse(strVal, out var parsed) && parsed > 0)
            return parsed;

        return null;
    }

    /// <summary>[fix(versions-schema-xsd)] Записывает номер активной версии документа в <c>__meta.activeVersion</c>.</summary>
    public static string WithActiveVersionNumber(string? dataJson, int? versionNumber)
    {
        var root = Parse(dataJson);
        var meta = root[MetaKey] as JsonObject;

        if (versionNumber is { } num and > 0)
        {
            meta ??= [];
            meta["activeVersion"] = num;
            root[MetaKey] = meta;
        }
        else if (meta is not null)
        {
            meta.Remove("activeVersion");
            if (meta.Count == 0)
                root.Remove(MetaKey);
        }

        return root.ToJsonString(Options);
    }

    /// <summary>[fix(versions-schema-xsd)] Код версии XML-схемы, зафиксированный в снимке версии.</summary>
    public static string? GetVersionSchemaCode(string? dataJson)
    {
        var root = Parse(dataJson);
        if (root[MetaKey] is not JsonObject meta || meta["schemaCode"] is not JsonValue value)
            return null;

        if (!value.TryGetValue<string>(out var code))
            return null;

        return string.IsNullOrWhiteSpace(code) ? null : code.Trim();
    }

    /// <summary>[fix(versions-schema-xsd)] Вид документа (kind), зафиксированный в снимке версии.</summary>
    public static string? GetVersionSchemaKind(string? dataJson)
    {
        var root = Parse(dataJson);
        if (root[MetaKey] is not JsonObject meta || meta["schemaKind"] is not JsonValue value)
            return null;

        if (!value.TryGetValue<string>(out var kind))
            return null;

        return string.IsNullOrWhiteSpace(kind) ? null : kind.Trim();
    }

    private static string? FindKeyIgnoreCase(JsonObject root, string key)
    {
        if (root.ContainsKey(key))
            return key;

        foreach (var pair in root)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                return pair.Key;
        }

        return null;
    }

    /// <summary>[fix(versions-schema-xsd)] Готовит JSON снимка версии с привязкой к схеме (очищая activeVersion).</summary>
    public static string WithVersionMeta(string? dataJson, string? schemaCode, string? schemaKind)
    {
        var root = Parse(dataJson);
        root.Remove(MetaKey);

        if (!string.IsNullOrWhiteSpace(schemaCode))
        {
            var meta = new JsonObject
            {
                ["schemaCode"] = schemaCode.Trim(),
            };
            if (!string.IsNullOrWhiteSpace(schemaKind))
                meta["schemaKind"] = schemaKind.Trim();
            root[MetaKey] = meta;
        }

        return root.ToJsonString(Options);
    }

    /// <summary>Заполненные разделы: по ним считается прогресс.</summary>
    public static IReadOnlyCollection<DocumentSectionCode> FilledSections(string? dataJson)
    {
        var root = Parse(dataJson);

        return Enum.GetValues<DocumentSectionCode>()
            .Where(section => root[DocumentSections.ToCode(section)] is not null)
            .ToArray();
    }

    private static JsonObject Parse(string? dataJson)
    {
        if (string.IsNullOrWhiteSpace(dataJson))
            return [];

        try
        {
            return JsonNode.Parse(dataJson) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
