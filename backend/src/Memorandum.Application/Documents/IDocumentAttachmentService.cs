using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;

namespace Memorandum.Application.Documents;

/// <summary>Вложения документа: загрузка, список, скачивание и удаление.</summary>
/// <remarks>
/// Файл живёт в хранилище, описание — в БД, связь — по хешу содержимого. Один и тот же
/// файл у документа хранится один раз: повторная загрузка возвращает прежнее вложение.
/// </remarks>
public interface IDocumentAttachmentService
{
    Task<Result<DocumentAttachmentDto>> UploadAsync(
        long documentId,
        AttachmentUpload upload,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentAttachmentDto>>> GetListAsync(
        long documentId,
        DocumentAttachmentQuery query,
        CancellationToken cancellationToken = default);

    Task<Result<DocumentAttachmentFileDto>> GetFileAsync(
        long documentId,
        long attachmentId,
        CancellationToken cancellationToken = default);

    /// <summary>Удаление: запись, аудит и файл в хранилище, если на него больше нет ссылок.</summary>
    Task<Result<bool>> DeleteAsync(
        long documentId,
        long attachmentId,
        CancellationToken cancellationToken = default);
}
