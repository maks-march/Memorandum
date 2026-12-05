using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;

namespace Memorandum.Application.Abstractions;

/// <summary>Параметры выборки проектов организации.</summary>
/// <remarks>
/// Отбор всегда идёт в пределах организации пользователя: чужой id в запросе
/// не расширяет выдачу, а фильтры только сужают её.
/// </remarks>
public sealed record ProjectQuery(
    string? Search = null,
    bool? Archived = null,
    long? ResponsibleId = null,
    WorkType? WorkType = null,
    int Page = 1,
    int PageSize = 20);

/// <summary>Элемент списка: проект и число его документов.</summary>
public sealed record ProjectListItem(Project Project, int DocumentsCount);

/// <summary>Страница списка проектов: позиции и общее количество по фильтру.</summary>
public sealed record ProjectPage(IReadOnlyList<ProjectListItem> Items, int Total);

public interface IProjectRepository : IRepository<Project>
{
    Task<ProjectPage> GetPageAsync(
        long organizationId,
        ProjectQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>Проект организации по названию: повторный запуск сидов не создаёт дубль.</summary>
    Task<Project?> FindByNameAsync(
        long organizationId,
        string name,
        CancellationToken cancellationToken = default);

    Task<int> CountDocumentsAsync(
        long projectId,
        IReadOnlyCollection<DocumentStatus>? statuses = null,
        CancellationToken cancellationToken = default);
}
