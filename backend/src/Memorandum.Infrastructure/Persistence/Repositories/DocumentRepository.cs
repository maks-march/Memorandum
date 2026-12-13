using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Documents;

namespace Memorandum.Infrastructure.Persistence.Repositories;

public sealed class DocumentRepository(AppDbContext db) : EfRepository<Document>(db), IDocumentRepository
{
    public async Task<DocumentPage> GetPageAsync(
        long organizationId,
        DocumentQuery query,
        CancellationToken cancellationToken = default)
    {
        // Проект и схема подгружаются вместе с документом: без них в строке
        // не будет кода схемы и названия проекта, а это запрос на каждую строку.
        var documents = Set
            .AsNoTracking()
            .Include(document => document.SchemaVersion)
            .Where(document => document.OrganizationId == organizationId && document.DeletedAt == null);

        // Архив — отдельный срез: без параметра показываются все документы,
        // archived=true — только архивные, archived=false — только рабочие.
        if (query.Archived is { } archived)
            documents = documents.Where(document => (document.Status == DocumentStatus.Archived) == archived);

        if (query.ProjectId is { } projectId)
            documents = documents.Where(document => document.ProjectId == projectId);

        if (query.Status is { } status)
            documents = documents.Where(document => document.Status == status);

        if (!string.IsNullOrWhiteSpace(query.SchemaCode))
        {
            var code = query.SchemaCode.Trim();
            documents = documents.Where(document => document.SchemaVersion!.Code == code);
        }

        if (query.Search is { Length: > 0 } search)
        {
            var pattern = $"%{Escape(search.Trim())}%";
            documents = documents.Where(document => EF.Functions.ILike(document.Title, pattern));
        }

        var total = await documents.CountAsync(cancellationToken);

        // Названия проекта и организации и ФИО автора берутся соединением:
        // таблица показывает их в каждой строке.
        var rows = await documents
            .Join(Db.Projects.AsNoTracking(),
                document => document.ProjectId,
                project => project.Id,
                (document, project) => new { document, project })
            .Join(Db.Organizations.AsNoTracking(),
                pair => pair.document.OrganizationId,
                organization => organization.Id,
                (pair, organization) => new { pair.document, pair.project, organization })
            .Select(row => new
            {
                row.document,
                ProjectName = row.project.Name,
                OrganizationName = row.organization.Name,
                // Автор — тот, кто последним менял документ: отдельного поля «создал» нет.
                AuthorName = Db.Users
                    .Where(user => user.FullName == row.document.UpdatedBy)
                    .Select(user => user.FullName)
                    .FirstOrDefault(),
            })
            .OrderBy(row => row.document.UpdatedAt)
            .ThenBy(row => row.document.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new DocumentListItem(
                row.document,
                row.ProjectName,
                row.OrganizationName,
                row.AuthorName))
            .ToArray();

        return new DocumentPage(items, total);
    }

    public Task<Document?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default) =>
        Set.Include(document => document.SchemaVersion)
            .Include(document => document.Project)
            .FirstOrDefaultAsync(document => document.Id == id, cancellationToken);

    public Task<Document?> GetDetailsAsync(long id, CancellationToken cancellationToken = default) =>
        // Части агрегата грузятся одним запросом: карточка показывает их все сразу.
        Set.Include(document => document.SchemaVersion!)
                // Комплект нужен проверке: XML валидируется по XSD версии схемы.
                .ThenInclude(version => version.PackageFiles)
            .Include(document => document.SchemaVersion!)
                .ThenInclude(version => version.Fields)
            .Include(document => document.Project)
            .Include(document => document.Organization)
            .Include(document => document.Participants)
            .Include(document => document.Versions)
            .Include(document => document.Checks)
            .Include(document => document.XmlArtifacts)
            .Include(document => document.Imports)
            .Include(document => document.Attachments)
            .AsSplitQuery()
            .FirstOrDefaultAsync(document => document.Id == id, cancellationToken);

    /// <summary>Есть ли в проекте документ с таким заголовком.</summary>
    public Task<bool> HasTitleAsync(
        long projectId,
        string title,
        CancellationToken cancellationToken = default) =>
        Set.AnyAsync(
            document => document.ProjectId == projectId
                        && document.DeletedAt == null
                        && document.Title == title,
            cancellationToken);

    public Task<int> CountBySchemaAsync(string schemaCode, CancellationToken cancellationToken = default) =>
        Set.AsNoTracking()
            .CountAsync(
                document => document.SchemaVersion!.Code == schemaCode && document.DeletedAt == null,
                cancellationToken);

    public Task<int> CountAsync(
        long projectId,
        DocumentStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var documents = Set.AsNoTracking()
            .Where(document => document.ProjectId == projectId && document.DeletedAt == null);

        if (status is { } value)
            documents = documents.Where(document => document.Status == value);

        return documents.CountAsync(cancellationToken);
    }

    // ILIKE считает «%» и «_» шаблонами: введённые пользователем символы
    // должны искаться буквально.
    private static string Escape(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
