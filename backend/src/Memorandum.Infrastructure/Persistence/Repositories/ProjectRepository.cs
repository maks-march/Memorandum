using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class ProjectRepository(AppDbContext db) : EfRepository<Project>(db), IProjectRepository
{
    public async Task<ProjectPage> GetPageAsync(
        long organizationId,
        ProjectQuery query,
        CancellationToken cancellationToken = default)
    {
        // Участники подгружаются сразу: по ним проверяется право на работу
        // с проектом, и без Include это превратилось бы в запрос на строку.
        var projects = Set
            .AsNoTracking()
            .Where(project => project.OrganizationId == organizationId);

        if (query.Archived is { } archived)
            projects = projects.Where(project => project.IsArchived == archived);

        if (query.ResponsibleId is { } responsibleId)
            projects = projects.Where(project => project.ResponsibleUserId == responsibleId);

        if (query.WorkType is { } workType)
            projects = projects.Where(project => project.WorkType == workType);

        // Поиск идёт по названию проекта и объекта: так поле «Поиск» ведёт себя в макете.
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{Escape(query.Search.Trim())}%";
            projects = projects.Where(project =>
                EF.Functions.ILike(project.Name, pattern) ||
                EF.Functions.ILike(project.ObjectName, pattern));
        }

        var total = await projects.CountAsync(cancellationToken);

        var pageItems = await projects
            .OrderByDescending(project => project.CreatedAt)
            .ThenByDescending(project => project.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        // Счётчики документов — один запрос на страницу, а не по запросу на проект.
        var ids = pageItems.Select(project => project.Id).ToArray();

        var counts = await Db.Documents
            .AsNoTracking()
            .Where(document => ids.Contains(document.ProjectId) && document.DeletedAt == null)
            .GroupBy(document => document.ProjectId)
            .Select(group => new { ProjectId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.ProjectId, item => item.Count, cancellationToken);

        var items = pageItems
            .Select(project => new ProjectListItem(
                project,
                counts.TryGetValue(project.Id, out var count) ? count : 0))
            .ToArray();

        return new ProjectPage(items, total);
    }

    public Task<Project?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default) =>
        // Участники нужны правилу «ответственный — только участник проекта»,
        // организация — проверке её активности при правке карточки.
        Set.Include(project => project.Members)
            .Include(project => project.Organization)
            .FirstOrDefaultAsync(project => project.Id == id, cancellationToken);

    public Task<bool> HasNameAsync(
        long organizationId,
        string name,
        long? exceptProjectId = null,
        CancellationToken cancellationToken = default) =>
        Set.AnyAsync(
            project => project.OrganizationId == organizationId
                       && project.Name == name
                       && (exceptProjectId == null || project.Id != exceptProjectId),
            cancellationToken);

    public Task<Project?> FindByNameAsync(
        long organizationId,
        string name,
        CancellationToken cancellationToken = default) =>
        Set.FirstOrDefaultAsync(
            project => project.OrganizationId == organizationId && project.Name == name,
            cancellationToken);

    public Task<int> CountDocumentsAsync(
        long projectId,
        IReadOnlyCollection<DocumentStatus>? statuses = null,
        CancellationToken cancellationToken = default,
        bool includeDeleted = false)
    {
        // [fix(audit-2026-12-26)] Поддержка includeDeleted для защиты от каскадного удаления soft-deleted документов вместе с проектом.
        var documents = Db.Documents
            .AsNoTracking()
            .Where(document => document.ProjectId == projectId && (includeDeleted || document.DeletedAt == null));

        if (statuses is { Count: > 0 })
            documents = documents.Where(document => statuses.Contains(document.Status));

        return documents.CountAsync(cancellationToken);
    }

    // [fix(audit-2026-12-26-v2)] Считаем все статусы документов проекта за 1 SQL-запрос GROUP BY.
    public async Task<IReadOnlyDictionary<DocumentStatus, int>> CountDocumentsByStatusAsync(
        long projectId,
        CancellationToken cancellationToken = default) =>
        await Db.Documents
            .AsNoTracking()
            .Where(document => document.ProjectId == projectId && document.DeletedAt == null)
            .GroupBy(document => document.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.Status, item => item.Count, cancellationToken);

    // ILIKE считает «%» и «_» шаблонами: символы, введённые пользователем,
    // должны искаться буквально.
    private static string Escape(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
