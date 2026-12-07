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

    /// <summary>
    /// Удалить проект. С документами — 409 <c>PROJECT_HAS_DOCUMENTS</c>:
    /// документы хранят версии и XML, их удаляют по одному.
    /// </summary>
    Task<Result> DeleteAsync(long projectId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ProjectMemberDto>>> GetMembersAsync(
        long projectId,
        CancellationToken cancellationToken = default);

    /// <summary>Добавить сотрудника организации в участники проекта.</summary>
    Task<Result<IReadOnlyList<ProjectMemberDto>>> AddMemberAsync(
        long projectId,
        long userId,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ProjectMemberDto>>> RemoveMemberAsync(
        long projectId,
        long userId,
        CancellationToken cancellationToken = default);
}
