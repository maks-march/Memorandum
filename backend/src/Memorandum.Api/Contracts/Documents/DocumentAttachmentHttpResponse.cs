namespace Memorandum.Api.Contracts.Documents;

/// <summary>Вложение документа: описание файла, без содержимого.</summary>
/// <param name="Id">Идентификатор вложения.</param>
/// <param name="FileName">Исходное имя файла.</param>
/// <param name="SizeBytes">Размер файла.</param>
/// <param name="ContentType">Тип содержимого.</param>
/// <param name="Sha256">Хеш содержимого: он же <c>ETag</c> скачивания.</param>
/// <param name="Section">Раздел документа.</param>
/// <param name="FieldId">Поле формы, если файл приложен к полю.</param>
/// <param name="RowIndex">Номер строки таблицы, если файл приложен к строке.</param>
/// <param name="UploadedBy">Кто загрузил.</param>
/// <param name="UploadedAt">Когда загружен.</param>
public sealed record DocumentAttachmentHttpResponse(
    long Id,
    string FileName,
    long SizeBytes,
    string ContentType,
    string Sha256,
    string Section,
    string? FieldId,
    int? RowIndex,
    string? UploadedBy,
    DateTime UploadedAt)
{
    public static DocumentAttachmentHttpResponse From(
        Memorandum.Application.Documents.Models.DocumentAttachmentDto dto) =>
        new(
            dto.Id,
            dto.FileName,
            dto.SizeBytes,
            dto.ContentType,
            dto.Sha256,
            dto.Section,
            dto.FieldId,
            dto.RowIndex,
            dto.UploadedBy,
            dto.UploadedAt);

    /// <summary>Моковое вложение для <c>/api/v1/mocks/documents/{id}/attachments</c>.</summary>
    public static DocumentAttachmentHttpResponse Mock(long id = 1) =>
        new(
            id,
            "Акт обследования.pdf",
            SizeBytes: 845120,
            "application/pdf",
            "9f2c1d3b4a5e6f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f8",
            "basis",
            "basis.documents.file",
            RowIndex: 0,
            "И. Петров",
            new DateTime(2026, 10, 24, 9, 0, 0, DateTimeKind.Utc));

    public static IReadOnlyList<DocumentAttachmentHttpResponse> MockList() => [Mock(1)];
}
