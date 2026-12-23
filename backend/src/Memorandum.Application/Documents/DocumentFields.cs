using System.Text.Json;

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
                result[property.Name] = property.Value.Clone();
        }
        catch (JsonException)
        {
            // Некорректный JSON в базе не должен ломать карточку: разделов просто нет.
        }

        return result;
    }

    /// <summary>Поле заполнено: значение есть и оно не пустое.</summary>
    public static bool HasValue(JsonElement? section, string sectionCode, string fieldId)
    {
        if (section is not { ValueKind: JsonValueKind.Object } data)
            return false;

        foreach (var path in FieldPaths(sectionCode, fieldId))
        {
            if (TryGet(data, path, out var value))
                return IsFilled(value);
        }

        return false;
    }

    /// <summary>Пути, по которым ищется значение: полный, короткий и вложенный.</summary>
    public static IEnumerable<string> FieldPaths(string sectionCode, string fieldId)
    {
        yield return fieldId;

        var prefix = sectionCode + ".";

        if (fieldId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            yield return fieldId[prefix.Length..];

        var dot = fieldId.LastIndexOf('.');

        if (dot > 0 && dot < fieldId.Length - 1)
            yield return fieldId[(dot + 1)..];
    }

    /// <summary>Поле в виде одного значения или массива строк для повторяющихся XSD-элементов.</summary>
    public static bool TryGetValues(
        JsonElement? section,
        string sectionCode,
        string fieldId,
        out IReadOnlyList<string> values)
    {
        values = [];
        if (section is not { ValueKind: JsonValueKind.Object } data)
            return false;

        foreach (var path in FieldPaths(sectionCode, fieldId))
        {
            if (!TryGet(data, path, out var value) || !IsFilled(value))
                continue;

            values = value.ValueKind == JsonValueKind.Array
                ? value.EnumerateArray().Where(IsFilled).Select(item => item.ValueKind == JsonValueKind.String
                    ? item.GetString()!.Trim()
                    : item.GetRawText()).ToArray()
                : [value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : value.GetRawText()];
            return values.Count > 0;
        }

        return false;
    }

    /// <summary>Значение по пути «группа.поле»: промежуточные узлы — объекты.</summary>
    public static bool TryGet(JsonElement data, string path, out JsonElement value)
    {
        value = default;
        var current = data;

        foreach (var part in path.Split('.'))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(part, out current))
                return false;
        }

        value = current;
        return true;
    }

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
        text = string.Empty;

        if (section is not { ValueKind: JsonValueKind.Object } data)
            return false;

        foreach (var path in FieldPaths(sectionCode, fieldId))
        {
            if (!TryGet(data, path, out var value) || !IsFilled(value))
                continue;

            text = value.ValueKind == JsonValueKind.String
                ? value.GetString()!.Trim()
                : value.GetRawText();

            return !string.IsNullOrWhiteSpace(text);
        }

        return false;
    }
}
