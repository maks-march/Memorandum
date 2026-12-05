using Memorandum.Application.Common;
using Memorandum.Application.Projects.Models;

namespace Memorandum.Application.Projects;

/// <summary>Чтение проектов организации: список, карточка, счётчики документов.</summary>
public interface IProjectService
{
    Task<Result<ProjectPageDto>> GetPageAsync(
        ProjectPageRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<ProjectDetailsDto>> GetDetailsAsync(
        long projectId,
        CancellationToken cancellationToken = default);

    Task<Result<ProjectDocumentsCountDto>> GetDocumentsCountAsync(
        long projectId,
        CancellationToken cancellationToken = default);
}
