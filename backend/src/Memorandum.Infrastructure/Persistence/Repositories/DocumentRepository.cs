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

        if (query.AuthorId is { } authorId)
        {
            // [fix(audit-2026-12-26)] Применяем фильтр по автору (UpdatedBy совпадает с ФИО или email выбранного пользователя).
            var author = await Db.Users
                .AsNoTracking()
                .Where(user => user.Id == authorId)
                .Select(user => new { user.FullName, user.Email })
                .FirstOrDefaultAsync(cancellationToken);

            if (author is null)
                return new DocumentPage([], 0);

            documents = documents.Where(document =>
                document.UpdatedBy == author.FullName || document.UpdatedBy == author.Email);
        }

        // [fix(audit-2026-12-26-v2)] Соединяем с Projects ДО поиска, чтобы поиск по ТЗ п. 5.16 искал
        // как по названию документа, так и по названию проекта.
        var withProject = documents
            .Join(Db.Projects.AsNoTracking(),
                document => document.ProjectId,
                project => project.Id,
                (document, project) => new { document, project });

        if (query.Search is { Length: > 0 } search)
        {
            var pattern = $"%{Escape(search.Trim())}%";
            withProject = withProject.Where(pair =>
                EF.Functions.ILike(pair.document.Title, pattern)
                || EF.Functions.ILike(pair.project.Name, pattern));
        }

        var total = await withProject.CountAsync(cancellationToken);

        // Названия проекта и организации и ФИО автора берутся соединением:
        // таблица показывает их в каждой строке.
        var projected = withProject
            .Join(Db.Organizations.AsNoTracking(),
                pair => pair.document.OrganizationId,
                organization => organization.Id,
                (pair, organization) => new { pair.document, pair.project, organization })
            .Select(row => new
            {
                row.document,
                ProjectName = row.project.Name,
                OrganizationName = row.organization.Name,
                // [fix(audit-2026-12-26)] Фолбэк на UpdatedBy, чтобы автор не пропадал при смене ФИО или записи email.
                AuthorName = Db.Users
                    .Where(user => user.FullName == row.document.UpdatedBy || user.Email == row.document.UpdatedBy)
                    .Select(user => user.FullName)
                    .FirstOrDefault() ?? row.document.UpdatedBy,
            });

        // [fix(audit-2026-12-26)] Применяем запрошенную сортировку (по умолчанию -updatedAt — свежие первыми).
        var ordered = (query.Sort?.Trim()) switch
        {
            "updatedAt" => projected.OrderBy(row => row.document.UpdatedAt),
            "createdAt" => projected.OrderBy(row => row.document.CreatedAt),
            "-createdAt" => projected.OrderByDescending(row => row.document.CreatedAt),
            "title" => projected.OrderBy(row => row.document.Title),
            "-title" => projected.OrderByDescending(row => row.document.Title),
            "status" => projected.OrderBy(row => row.document.Status),
            "-status" => projected.OrderByDescending(row => row.document.Status),
            _ => projected.OrderByDescending(row => row.document.UpdatedAt),
        };

        var rows = await ordered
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

    public async Task<DocumentPage> GetAdminPageAsync(
        DocumentAdminQuery query,
        CancellationToken cancellationToken = default)
    {
        var documents = Set
            .AsNoTracking()
            .Include(document => document.SchemaVersion)
            .Where(document => document.DeletedAt == null);

        if (query.ProjectId is { } projectId)
            documents = documents.Where(document => document.ProjectId == projectId);

        if (query.Status is { } status)
            documents = documents.Where(document => document.Status == status);

        if (query.Kind is { } kind)
            documents = documents.Where(document => document.Kind == kind);

        if (query.OrganizationId is { } organizationId)
            documents = documents.Where(document => document.OrganizationId == organizationId);

        if (!string.IsNullOrWhiteSpace(query.SchemaCode))
        {
            var schemaCode = query.SchemaCode.Trim();
            documents = documents.Where(document => document.SchemaVersion!.Code == schemaCode);
        }

        // [fix(audit-2026-12-26-v2)] В админском списке также ищем по названию документа и названию проекта.
        var withProject = documents
            .Join(Db.Projects.AsNoTracking(),
                document => document.ProjectId,
                project => project.Id,
                (document, project) => new { document, project });

        if (query.Search is { Length: > 0 } search)
        {
            var pattern = $"%{Escape(search.Trim())}%";
            withProject = withProject.Where(pair =>
                EF.Functions.ILike(pair.document.Title, pattern)
                || EF.Functions.ILike(pair.project.Name, pattern));
        }

        var total = await withProject.CountAsync(cancellationToken);

        // Организация нужна в строке: перечень не ограничен одной организацией.
        var ordered = withProject
            .Join(Db.Organizations.AsNoTracking(),
                pair => pair.document.OrganizationId,
                organization => organization.Id,
                (pair, organization) => new { pair.document, pair.project, organization })
            .Select(row => new
            {
                row.document,
                row.project.Name,
                OrganizationName = row.organization.Name,
                AuthorName = Db.Users
                    .Where(user => user.FullName == row.document.UpdatedBy || user.Email == row.document.UpdatedBy)
                    .Select(user => user.FullName)
                    .FirstOrDefault() ?? row.document.UpdatedBy,
            });

        var orderedRows = query.Sort switch
        {
            AdminSort.LastUpdatedLast => ordered.OrderBy(row => row.document.UpdatedAt),
            AdminSort.TitleFirst => ordered.OrderBy(row => row.document.Title),
            AdminSort.TitleLast => ordered.OrderByDescending(row => row.document.Title),
            _ => ordered.OrderByDescending(row => row.document.UpdatedAt),
        };

        // Идентификатор добивает порядок: без него строки с одинаковым временем
        // переезжают между страницами.
        var rows = await orderedRows
            .ThenBy(row => row.document.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new DocumentListItem(
                row.document,
                row.Name,
                row.OrganizationName,
                row.AuthorName))
            .ToArray();

        return new DocumentPage(items, total);
    }

    public async Task<IReadOnlyDictionary<string, int>> CountBySchemasAsync(
        CancellationToken cancellationToken = default)
    {
        var rows = await Db.Documents
            .AsNoTracking()
            .Where(document => document.DeletedAt == null)
            .GroupBy(document => new { document.Kind, document.SchemaVersion!.Code })
            .Select(group => new { group.Key.Kind, group.Key.Code, Count = group.Count() })
            .ToListAsync(cancellationToken);

        // Вид и код версии вместе однозначно адресуют версию.
        return rows.ToDictionary(
            row => $"{row.Kind}:{row.Code}",
            row => row.Count,
            StringComparer.OrdinalIgnoreCase);
    }

    public Task<Document?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default) =>
        Set.Include(document => document.SchemaVersion)
            .Include(document => document.Project)
                // [fix(audit-2026-12-26)] Подгружаем участников проекта для Document.AssignResponsible (Project.HasMember).
                .ThenInclude(project => project.Members)
            .FirstOrDefaultAsync(document => document.Id == id, cancellationToken);

    public Task<Document?> GetDetailsAsync(long id, CancellationToken cancellationToken = default) =>
        // Части агрегата грузятся одним запросом: карточка показывает их все сразу.
        Set.Include(document => document.SchemaVersion!)
                // Комплект нужен проверке: XML валидируется по XSD версии схемы.
                .ThenInclude(version => version.PackageFiles)
            .Include(document => document.SchemaVersion!)
                .ThenInclude(version => version.Fields)
            // Разделы манифеста: по ним строятся форма, прогресс и предпросмотр.
            .Include(document => document.SchemaVersion!)
                .ThenInclude(version => version.Sections)
            .Include(document => document.Project)
                // [fix(audit-2026-12-26)] Подгружаем участников проекта для Document.AssignResponsible (Project.HasMember).
                .ThenInclude(project => project.Members)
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

    public Task<int> CountBySchemaAsync(
        string kind,
        string schemaCode,
        CancellationToken cancellationToken = default) =>
        Set.AsNoTracking()
            .CountAsync(
                document => document.Kind == kind
                            && document.SchemaVersion!.Code == schemaCode
                            && document.DeletedAt == null,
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
