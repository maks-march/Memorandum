using Memorandum.Domain.Common;

namespace Memorandum.Domain.Documents;

/// <summary>
/// Файл-приложение к документу: акты, письма, выписки по разделу и полю формы.
/// </summary>
/// <remarks>
/// Содержимое хранится вне БД по ключу <c>StorageKey</c>: в таблице только описание файла,
/// хеш и размер. Вложения не влияют на XML-выгрузку — в схеме нет узлов под файлы;
/// обязательность вложения проверяет правило <c>attached_file_missing</c> контура
/// <c>rules</c>. Удаление стирает запись целиком: файл — не часть содержимого документа,
/// и восстанавливать его вместе с мягко удалённым документом не из чего.
/// </remarks>
public sealed class DocumentAttachment : AuditableEntity
{
    public const int FileNameMaxLength = 255;
    public const int ContentTypeMaxLength = 100;
    public const int SectionMaxLength = Memorandum.Domain.Schemas.SchemaSection.CodeMaxLength;
    public const int FieldIdMaxLength = 100;
    public const int Sha256Length = 64;

    /// <summary>Предел размера одного файла: документы экспертизы крупнее не бывают.</summary>
    public const long MaxSizeBytes = 20L * 1024 * 1024;

    /// <summary>Предел числа файлов у документа.</summary>
    public const int MaxPerDocument = 10;

    /// <summary>
    /// Допустимые типы: расширение и тип содержимого проверяются вместе, иначе под видом
    /// pdf загрузится что угодно.
    /// </summary>
    private static readonly (string Extension, string[] ContentTypes)[] Allowed =
    [
        (".pdf", ["application/pdf"]),
        (".doc", ["application/msword", "application/octet-stream"]),
        (".docx", ["application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            "application/zip", "application/octet-stream"]),
        (".xls", ["application/vnd.ms-excel", "application/octet-stream"]),
        (".xlsx", ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "application/zip", "application/octet-stream"]),
        (".xml", ["application/xml", "text/xml", "application/octet-stream"]),
        (".jpg", ["image/jpeg"]),
        (".jpeg", ["image/jpeg"]),
        (".png", ["image/png"]),
        (".tif", ["image/tiff"]),
        (".tiff", ["image/tiff"]),
        (".zip", ["application/zip", "application/x-zip-compressed", "application/octet-stream"]),
        // [fix(audit-2026-12-26-v2)] Поддержка файлов отсоединённой электронной подписи (.sig/.sgn/.p7s) для формы состава ПД.
        (".sig", ["application/pgp-signature", "application/pkcs7-signature", "application/octet-stream", "text/plain"]),
        (".sgn", ["application/pgp-signature", "application/pkcs7-signature", "application/octet-stream", "text/plain"]),
        (".p7s", ["application/pkcs7-signature", "application/x-pkcs7-signature", "application/octet-stream"]),
    ];

    /// <summary>Исполняемые расширения запрещены: проверки на вирусы в сервисе нет.</summary>
    private static readonly string[] Forbidden = [".exe", ".dll", ".js", ".bat", ".cmd", ".ps1", ".sh"];

    private DocumentAttachment()
    {
    }

    internal DocumentAttachment(
        Document document,
        string? fileName,
        string? contentType,
        long sizeBytes,
        string? sha256,
        string? section,
        string? fieldId,
        int? rowIndex,
        DateTime utcNow,
        long? uploadedByUserId,
        string? createdBy)
    {
        Document = document;
        DocumentId = document.Id;
        OrganizationId = document.OrganizationId;
        FileName = SanitizeFileName(fileName);
        ContentType = Guard.Required(contentType, "Тип файла", ContentTypeMaxLength).ToLowerInvariant();
        SizeBytes = Guard.NotNegative(sizeBytes, "Размер файла");
        Sha256 = Guard.Matches(sha256, "Хеш файла", Guard.Sha256(), "64 шестнадцатеричных символа", Sha256Length);
        Section = Guard.Required(section, "Раздел", SectionMaxLength);
        FieldId = Guard.Optional(fieldId, "Поле", FieldIdMaxLength);
        RowIndex = rowIndex;
        UploadedByUserId = uploadedByUserId;
        UploadedBy = createdBy;
        UploadedAt = utcNow;
        StorageKey = StorageKeyOf(OrganizationId, document.Id, Sha256);

        MarkCreated(utcNow, createdBy);
    }

    public long DocumentId { get; private set; }

    public Document Document { get; private set; } = null!;

    /// <summary>Организация документа: по ней файл раскладывается в хранилище.</summary>
    public long OrganizationId { get; private set; }

    /// <summary>Исходное имя файла: показывается пользователю и уходит в скачивание.</summary>
    public string FileName { get; private set; } = null!;

    public string ContentType { get; private set; } = null!;

    public long SizeBytes { get; private set; }

    /// <summary>Хеш содержимого: адрес файла в хранилище и <c>ETag</c> скачивания.</summary>
    public string Sha256 { get; private set; } = null!;

    /// <summary>Раздел документа, к которому относится файл.</summary>
    public string Section { get; private set; } = null!;

    /// <summary>Поле формы, к которому относится файл: у вложений раздела его нет.</summary>
    public string? FieldId { get; private set; }

    /// <summary>Номер строки таблицы: у вложения к строке он задан.</summary>
    public int? RowIndex { get; private set; }

    public long? UploadedByUserId { get; private set; }

    /// <summary>Кто загрузил: имя на момент загрузки, а не ссылка на учётную запись.</summary>
    public string? UploadedBy { get; private set; }

    public DateTime UploadedAt { get; private set; }

    /// <summary>Путь файла в хранилище: <c>{organizationId}/{documentId}/{sha256}</c>.</summary>
    public string StorageKey { get; private set; } = null!;

    /// <summary>Ключ файла в хранилище: один файл — один ключ, сколько бы раз его ни приложили.</summary>
    public static string StorageKeyOf(long organizationId, long documentId, string? sha256) =>
        $"{organizationId}/{documentId}/{sha256}";

    /// <summary>Расширение файла в нижнем регистре: по нему проверяются допустимые типы.</summary>
    public static string ExtensionOf(string? fileName) =>
        Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

    /// <summary>Тип файла допустим: расширение из списка и совпадающий тип содержимого.</summary>
    public static bool IsAllowedType(string? fileName, string? contentType)
    {
        var extension = ExtensionOf(fileName);

        if (Forbidden.Contains(extension))
            return false;

        var expected = Allowed.FirstOrDefault(item => item.Extension == extension);

        return expected.ContentTypes is not null
               && !string.IsNullOrWhiteSpace(contentType)
               && expected.ContentTypes.Contains(contentType.Trim().ToLowerInvariant(), StringComparer.Ordinal);
    }

    /// <summary>Допустимые расширения одним списком: для текста ошибки.</summary>
    public static string AllowedExtensions =>
        string.Join(", ", Allowed.Select(item => item.Extension.TrimStart('.')).Distinct());

    /// <summary>
    /// Имя файла чистится от разделителей пути и управляющих символов: имя приходит
    /// от клиента и попадает в заголовок ответа.
    /// </summary>
    private static string SanitizeFileName(string? fileName)
    {
        var name = Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/')).Trim();

        var cleaned = new string(name
            .Where(ch => !char.IsControl(ch) && ch != '\0')
            .ToArray())
            .Trim()
            .Trim('.');

        return cleaned.Length == 0
            ? throw new ValidationException(ErrorCodes.Required, "Поле «Имя файла» обязательно для заполнения.")
            : cleaned[..Math.Min(cleaned.Length, FileNameMaxLength)];
    }
}
