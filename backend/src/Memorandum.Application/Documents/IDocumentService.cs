using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;

namespace Memorandum.Application.Documents;

/// <summary>Документы организации: список, карточка, создание и архив.</summary>
public interface IDocumentService
{
    Task<Result<DocumentPageDto>> GetPageAsync(
        DocumentPageRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<DocumentListItemDto>> GetAsync(
        long documentId,
        CancellationToken cancellationToken = default);

    Task<Result<DocumentListItemDto>> CreateAsync(
        long projectId,
        CreateDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<Result> ArchiveAsync(long documentId, CancellationToken cancellationToken = default);

    Task<Result> UnarchiveAsync(long documentId, CancellationToken cancellationToken = default);
}
