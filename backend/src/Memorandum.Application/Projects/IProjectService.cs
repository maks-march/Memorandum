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

/// <summary>
/// Изменение проектов организации: создание, правка карточки, архив.
/// </summary>
/// <remarks>
/// Отдельный сервис, а не методы чтения: у изменений другие зависимости
/// (участники, проверка названия, сохранение) и другой набор тестов.
/// </remarks>
public interface IProjectCardService
{
    Task<Result<ProjectDetailsDto>> CreateAsync(
        CreateProjectRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<ProjectDetailsDto>> UpdateAsync(
        long projectId,
        UpdateProjectRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<ProjectDetailsDto>> ArchiveAsync(
        long projectId,
        CancellationToken cancellationToken = default);

    Task<Result<ProjectDetailsDto>> UnarchiveAsync(
        long projectId,
        CancellationToken cancellationToken = default);
}
