using Memorandum.Domain.Common;

namespace Memorandum.Domain.Documents;

/// <summary>Файл XML, собранный по проверенному документу.</summary>
/// <remarks>
/// Хранится содержимое и хеш: XML собирается из проверки, но выгружается ровно то,
/// что сохранили, — повторная сборка по изменившемуся документу дала бы другой файл.
/// </remarks>
public sealed class XmlArtifact : AuditableEntity
{
    public const int Sha256Length = 64;
    public const int FileNameMaxLength = 255;

    /// <summary>Предел размера XML: пояснительная записка на порядки меньше.</summary>
    public const int MaxContentLength = 8 * 1024 * 1024;

    private XmlArtifact()
    {
    }

    internal XmlArtifact(
        Document document,
        DocumentCheck check,
        string? sha256,
        long sizeBytes,
        DateTime utcNow,
        string? createdBy,
        string? content = null)
    {
        Document = document;
        DocumentId = document.Id;
        Check = check;
        CheckId = check.Id;
        Sha256 = Guard.Matches(sha256, "Хеш XML", Guard.Sha256(), "64 шестнадцатеричных символа", Sha256Length);
        SizeBytes = Guard.NotNegative(sizeBytes, "Размер XML");
        Content = Guard.Required(content, "Содержимое XML", MaxContentLength);
        GeneratedAt = utcNow;

        MarkCreated(utcNow, createdBy);
    }

    public long DocumentId { get; private set; }

    public Document Document { get; private set; } = null!;

    /// <summary>Проверка, по результатам которой собран XML.</summary>
    public long CheckId { get; private set; }

    public DocumentCheck Check { get; private set; } = null!;

    public DateTime GeneratedAt { get; private set; }

    public string Sha256 { get; private set; } = null!;

    public long SizeBytes { get; private set; }

    /// <summary>Содержимое XML: выгружается как есть, без повторной сборки.</summary>
    public string Content { get; private set; } = null!;

    /// <summary>Код версии схемы, по которой собран XML.</summary>
    public string SchemaCode => Check.SchemaVersion?.Code ?? string.Empty;

    /// <summary>Имя файла для скачивания: заголовок документа и код версии схемы.</summary>
    public string SuggestedFileName => $"{Sanitize(Check.SchemaVersion?.Code ?? "document")}-{Document.Title}.xml";

    /// <summary>
    /// Имя файла не должно ломать заголовок ответа: из заголовка документа
    /// убираются разделители пути и служебные символы.
    /// </summary>
    private static string Sanitize(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Select(ch => invalid.Contains(ch) ? ' ' : ch).ToArray()).Trim();

        return cleaned.Length == 0 ? "document" : cleaned[..Math.Min(cleaned.Length, FileNameMaxLength / 2)];
    }
}
