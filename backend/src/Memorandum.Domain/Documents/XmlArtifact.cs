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
    public const int SchemaCodeMaxLength = 20;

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
        string? content = null,
        string? schemaCode = null,
        int serializerVersion = 0,
        int dataVersion = 0)
    {
        Document = document;
        DocumentId = document.Id;
        Check = check;
        CheckId = check.Id;
        Sha256 = Guard.Matches(sha256, "Хеш XML", Guard.Sha256(), "64 шестнадцатеричных символа", Sha256Length);
        SizeBytes = Guard.NotNegative(sizeBytes, "Размер XML");
        Content = Guard.Required(content, "Содержимое XML", MaxContentLength);
        SchemaVersionId = document.SchemaVersionId;
        SchemaCode = Guard.Required(schemaCode, "Код версии схемы", SchemaCodeMaxLength);
        SerializerVersion = serializerVersion;
        DataVersion = dataVersion;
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

    /// <summary>Версия схемы, по которой собран файл: артефакт переживает смену редакции.</summary>
    public long SchemaVersionId { get; private set; }

    /// <summary>Код версии схемы, по которой собран XML.</summary>
    public string SchemaCode { get; private set; } = null!;

    /// <summary>Версия правил сериализации: по ней видно, по каким правилам собран файл.</summary>
    public int SerializerVersion { get; private set; }

    /// <summary>Номер правки содержимого, из которого собран файл.</summary>
    public int DataVersion { get; private set; }

    /// <summary>
    /// Имя файла для скачивания: «ПЗ-01.07-42-9f2c1d3b.xml» — вид, версия схемы,
    /// документ и первые восемь символов хеша. По имени видно, какая выгрузка ушла.
    /// </summary>
    public string SuggestedFileName =>
        $"ПЗ-{Sanitize(SchemaCode)}-{DocumentId}-{Sha256[..8]}.xml";

    /// <summary>Адрес артефакта: по нему скачивается именно эта выгрузка.</summary>
    public string Location => $"/documents/{DocumentId}/xml/{Sha256}";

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
