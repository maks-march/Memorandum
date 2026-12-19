using System.Globalization;
using System.Text.Json;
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

    private DocumentContext(
        IReadOnlyDictionary<string, JsonElement> sections,
        DocumentObjectSnapshot snapshot,
        IReadOnlyCollection<DocumentParticipant> participants,
        IReadOnlyCollection<DocumentAttachment> attachments)
    {
        _sections = sections;
        Snapshot = snapshot;
        Participants = participants;
        Attachments = attachments;
    }

    public DocumentObjectSnapshot Snapshot { get; }

    public IReadOnlyCollection<DocumentParticipant> Participants { get; }

    /// <summary>Вложения документа: по ним проверяется наличие файла у поля.</summary>
    public IReadOnlyCollection<DocumentAttachment> Attachments { get; }

    public static DocumentContext Create(Document? document, string? dataJson)
    {
        var snapshot = document?.Object ?? DocumentObjectSnapshot.Empty;
        var participants = document?.Participants ?? [];
        var attachments = document?.Attachments ?? [];

        return new DocumentContext(DocumentFields.Sections(dataJson), snapshot, participants, attachments);
    }

    /// <summary>Значение поля раздела: <c>tep.area</c> ищется и по короткому имени.</summary>
    public string? Text(string fieldId)
    {
        var dot = fieldId.IndexOf('.', StringComparison.Ordinal);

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
        var section = DocumentSections.ParseCode(field.Section);

        if (section is null)
            return false;

        var code = DocumentSections.ToCode(section.Value);
        _sections.TryGetValue(code, out var data);

        return DocumentFields.HasValue(data, code, field.FieldId);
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
    /// Заполненные поля-справочники: правила проверяют их значения по словарю версии.
    /// Ключ — идентификатор поля, значение — код из справочника.
    /// </summary>
    public IEnumerable<(string FieldId, string Value)> ReferenceValues()
    {
        foreach (var (section, data) in _sections)
        {
            if (data.ValueKind != JsonValueKind.Object)
                continue;

            foreach (var property in data.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                    continue;

                var value = property.Value.GetString();

                if (!string.IsNullOrWhiteSpace(value) && LooksLikeCode(value))
                    yield return ($"{section}.{property.Name}", value);
            }
        }
    }

    /// <summary>Код значения, а не произвольный текст: без пробелов, короткий.</summary>
    private static bool LooksLikeCode(string value) =>
        value.Length <= 64 && !value.Contains(' ', StringComparison.Ordinal);
}
