using Memorandum.Application.Common;

namespace Memorandum.Application.Documents.Models;

/// <summary>Вложение документа: описание файла без содержимого.</summary>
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
/// <param name="Existed">Файл с таким содержимым уже был приложен к документу.</param>
public sealed record DocumentAttachmentDto(
    long Id,
    string FileName,
    long SizeBytes,
    string ContentType,
    string Sha256,
    string Section,
    string? FieldId,
    int? RowIndex,
    string? UploadedBy,
    DateTime UploadedAt,
    bool Existed = false);

/// <summary>Содержимое вложения для скачивания: файл вместе с его описанием.</summary>
public sealed record DocumentAttachmentFileDto(DocumentAttachmentDto Attachment, byte[] Content);

/// <summary>Загруженный файл: имя, тип и содержимое из формы.</summary>
public sealed record AttachmentUpload(
    string? FileName,
    string? ContentType,
    string? Section,
    string? FieldId,
    int? RowIndex,
    byte[] Content);

/// <summary>Параметры выборки вложений: раздел и поле формы.</summary>
public sealed record DocumentAttachmentQuery(string? Section = null, string? FieldId = null);
