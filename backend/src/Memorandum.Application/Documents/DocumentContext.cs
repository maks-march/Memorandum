using System.Globalization;
using System.Text.Json;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Documents;

namespace Memorandum.Application.Documents;

/// <summary>
/// Содержимое документа, снимок объекта и участники — в виде, удобном правилам.
/// </summary>
/// <remarks>
/// Правила контура читают значения по идентификатору поля каталога и по пути
/// «раздел.поле», поэтому чтение собрано в одном месте: полевая проверка и правила
/// должны одинаково понимать, что поле заполнено.
/// </remarks>
internal sealed class DocumentContext
{
    private readonly IReadOnlyDictionary<string, JsonElement> _sections;
    private readonly IReadOnlyDictionary<string, Domain.Schemas.SchemaField> _fields;
    private readonly CompiledSchema? _compiled;

    private DocumentContext(
        IReadOnlyDictionary<string, JsonElement> sections,
        IReadOnlyDictionary<string, Domain.Schemas.SchemaField> fields,
        DocumentObjectSnapshot snapshot,
        IReadOnlyCollection<DocumentParticipant> participants,
        IReadOnlyCollection<DocumentAttachment> attachments,
        Domain.Projects.ObjectKind? activeObjectKind,
        CompiledSchema? compiled)
    {
        _sections = sections;
        _fields = fields;
        Snapshot = snapshot;
        Participants = participants;
        Attachments = attachments;
        ActiveObjectKind = activeObjectKind;
        _compiled = compiled;
    }

    public DocumentObjectSnapshot Snapshot { get; }

    public IReadOnlyCollection<DocumentParticipant> Participants { get; }

    /// <summary>Вложения документа: по ним проверяется наличие файла у поля.</summary>
    public IReadOnlyCollection<DocumentAttachment> Attachments { get; }

    // [fix(form-validation)] Активный тип объекта для фильтрации взаимоисключающих веток ObjectDescription.
    public Domain.Projects.ObjectKind? ActiveObjectKind { get; }

    internal IReadOnlyDictionary<string, JsonElement> SectionMap => _sections;

    public static DocumentContext Create(
        Document? document,
        string? dataJson,
        Domain.Schemas.SchemaVersion? schema = null,
        CompiledSchema? compiled = null,
        Domain.Projects.ObjectKind? activeObjectKind = null)
    {
        var snapshot = document?.Object ?? DocumentObjectSnapshot.Empty;
        var participants = document?.Participants ?? [];
        var attachments = document?.Attachments ?? [];
        var fields = (schema is null ? Array.Empty<Domain.Schemas.SchemaField>() : schema.Fields)
            .ToDictionary(field => field.FieldId, StringComparer.OrdinalIgnoreCase);

        return new DocumentContext(
            DocumentFields.Sections(dataJson),
            fields,
            snapshot,
            participants,
            attachments,
            activeObjectKind ?? document?.Object.ObjectKind,
            compiled);
    }

    /// <summary>Перегрузка совместимости для тестов, передающих activeObjectKind четвёртым аргументом.</summary>
    public static DocumentContext Create(
        Document? document,
        string? dataJson,
        Domain.Schemas.SchemaVersion? schema,
        Domain.Projects.ObjectKind? activeObjectKind) =>
        Create(document, dataJson, schema, compiled: null, activeObjectKind: activeObjectKind);

    /// <summary>Значение поля раздела: <c>tep.area</c> ищется и по короткому имени.</summary>
    public string? Text(string fieldId)
    {
        var dot = fieldId.IndexOf('.', StringComparison.Ordinal);
        _fields.TryGetValue(fieldId, out var definition);
        if (definition is null && dot > 0)
        {
            var requestedSection = fieldId[..dot];
            var requestedField = fieldId[(dot + 1)..];
            definition = _fields.Values.FirstOrDefault(field =>
                string.Equals(field.Section, requestedSection, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(field.FieldId, requestedField, StringComparison.OrdinalIgnoreCase)
                    || field.FieldId.EndsWith("." + requestedField, StringComparison.OrdinalIgnoreCase)));
        }
        if (definition is not null)
        {
            _sections.TryGetValue(definition.Section, out var schemaData);
            return DocumentFields.TryGetText(schemaData, definition.Section, definition, out var schemaText)
                ? schemaText
                : null;
        }


        if (dot <= 0 || dot == fieldId.Length - 1)
            return null;

        var section = fieldId[..dot];
        var field = fieldId[(dot + 1)..];

        _sections.TryGetValue(section, out var data);

        return DocumentFields.TryGetText(data, section, field, out var text) ? text : null;
    }

    public bool HasValue(string fieldId) => Text(fieldId) is { Length: > 0 };

    /// <summary>
    /// Приложен ли к полю файл: вложение адресуется полем каталога или разделом,
    /// если у вложения нет своего поля.
    /// </summary>
    public bool HasAttachment(string fieldId) =>
        Attachments.Any(attachment =>
            string.Equals(attachment.FieldId, fieldId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Заполнено ли поле каталога: проверяется и полный, и короткий ключ.</summary>
    public bool HasValue(Domain.Schemas.SchemaField field)
    {
        _sections.TryGetValue(field.Section, out var data);
        return DocumentFields.HasValue(data, field.Section, field);
    }

    /// <summary>[fix(form-validation)] Все заполненные значения поля (включая элементы повторяемых массивов).</summary>
    public IReadOnlyList<string> Values(Domain.Schemas.SchemaField field)
    {
        _sections.TryGetValue(field.Section, out var data);
        return DocumentFields.TryGetValues(data, field.Section, field, out var values) ? values : [];
    }

    /// <summary>[fix(form-validation)] Все JSON-экземпляры контейнера по точечному пути (для универсальных правил xs:choice).</summary>
    public IReadOnlyList<JsonElement> GetContainerInstances(string sectionCode, string containerDotPath)
    {
        _sections.TryGetValue(sectionCode, out var data);
        return DocumentFields.GetContainerInstances(data, sectionCode, containerDotPath);
    }

    /// <summary>Число из поля: сумма, граница диапазона.</summary>
    public bool TryNumber(string fieldId, out decimal value)
    {
        value = 0;

        return Text(fieldId) is { Length: > 0 } text
               && decimal.TryParse(
                   text.Replace(" ", string.Empty).Replace(',', '.'),
                   NumberStyles.Number,
                   CultureInfo.InvariantCulture,
                   out value);
    }

    /// <summary>Числа строк таблицы: <c>rows[0].value</c> по короткому имени колонки.</summary>
    public IReadOnlyList<decimal> SumRows(string tableFieldId, string columnFieldId)
    {
        var dot = tableFieldId.IndexOf('.', StringComparison.Ordinal);

        if (dot <= 0)
            return [];

        var section = tableFieldId[..dot];
        _sections.TryGetValue(section, out var data);

        if (data.ValueKind != JsonValueKind.Object)
            return [];

        var column = columnFieldId[(columnFieldId.LastIndexOf('.') + 1)..];

        if (!DocumentFields.TryGet(data, tableFieldId[(dot + 1)..], out var rows)
            || rows.ValueKind != JsonValueKind.Array)
            return [];

        var values = new List<decimal>();

        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind == JsonValueKind.Object
                && DocumentFields.TryGet(row, column, out var cell)
                && cell.ValueKind != JsonValueKind.Null
                && decimal.TryParse(
                    cell.ToString().Replace(" ", string.Empty).Replace(',', '.'),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var number))
                values.Add(number);
        }

        return values;
    }

    /// <summary>
    /// [fix(form-validation)] Заполненные поля-справочники активных веток:
    /// возвращают код словаря, путь XML и все заполненные значения (включая значения с пробелами и элементы массивов).
    /// </summary>
    public IEnumerable<(string Section, string FieldId, string DictionaryCode, string Value, string? XmlPath)> ReferenceValues()
    {
        foreach (var field in _fields.Values.Where(field => !string.IsNullOrWhiteSpace(field.Dictionary)))
        {
            _sections.TryGetValue(field.Section, out var data);
            if (ObjectDescriptionScope.IsInactiveBranch(field, ActiveObjectKind, data, _compiled, field.Section))
                continue;

            if (!DocumentFields.TryGetValues(data, field.Section, field, out var values))
                continue;

            foreach (var value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    yield return (field.Section, field.FieldId, field.Dictionary!.Trim(), value.Trim(), field.XmlPath);
            }
        }
    }

    /// <summary>Все поля каталога активных веток (для доменных правил вроде сроков строительства).</summary>
    internal IEnumerable<Domain.Schemas.SchemaField> ActiveFields()
    {
        foreach (var field in _fields.Values)
        {
            _sections.TryGetValue(field.Section, out var data);
            if (!ObjectDescriptionScope.IsInactiveBranch(field, ActiveObjectKind, data, _compiled, field.Section))
                yield return field;
        }
    }
}
