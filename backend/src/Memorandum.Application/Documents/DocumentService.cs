using FluentValidation;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Admin;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

public sealed class DocumentService(
    IDocumentRepository documents,
    IProjectRepository projects,
    IOrganizationRepository organizations,
    ISchemaVersionRepository schemas,
    IAuditLog audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IValidator<DocumentPageRequest> pageValidator,
    IValidator<CreateDocumentRequest> createValidator,
    IUserRepository? users = null) : IDocumentService
{
    public async Task<Result<DocumentPageDto>> GetPageAsync(
        DocumentPageRequest request,
        CancellationToken cancellationToken = default)
    {
        var validation = await pageValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result<DocumentPageDto>.Failure(validation.ToError());

        var access = await ResolveAccessAsync(requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentPageDto>.Failure(access.Error);

        var membership = access.Value;

        // Проект из фильтра обязан быть своим: иначе параметр стал бы способом
        // посмотреть документы чужой организации.
        if (request.ProjectId is { } projectId)
        {
            var project = await projects.GetByIdAsync(projectId, cancellationToken);

            if (project is null || project.OrganizationId != membership.OrganizationId)
                return Result<DocumentPageDto>.Failure(Error.NotFound("Проект", projectId));
        }

        var query = new DocumentQuery(
            request.Search,
            request.ProjectId,
            ParseStatus(request.Status),
            request.SchemaCode,
            request.AuthorId,
            request.Archived,
            string.IsNullOrWhiteSpace(request.Sort) ? "-updatedAt" : request.Sort,
            request.Page,
            request.PageSize);

        var page = await documents.GetPageAsync(membership.OrganizationId, query, cancellationToken);

        return Result<DocumentPageDto>.Success(new DocumentPageDto(
            page.Items.Select(Map).ToArray(),
            page.Total,
            request.Page,
            request.PageSize));
    }

    public async Task<Result<DocumentListItemDto>> GetAsync(
        long documentId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveDocumentAsync(documentId, requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentListItemDto>.Failure(access.Error);

        var document = access.Value.Document;
        var project = await projects.GetByIdAsync(document.ProjectId, cancellationToken);
        var organization = await organizations.GetByIdAsync(document.OrganizationId, cancellationToken);

        return Result<DocumentListItemDto>.Success(
            Map(new DocumentListItem(
                document,
                project?.Name ?? string.Empty,
                organization?.Name ?? string.Empty,
                document.UpdatedBy)));
    }

    public async Task<Result<DocumentListItemDto>> CreateAsync(
        long projectId,
        CreateDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        // [fix(audit-2026-12-26-v2)] Сначала проверяем доступ/роль (403 для Viewer), затем валидируем тело запроса.
        var access = await ResolveProjectAsync(projectId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<DocumentListItemDto>.Failure(access.Error);

        var validation = await createValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result<DocumentListItemDto>.Failure(validation.ToError());

        var (project, membership) = access.Value;

        if (await documents.HasTitleAsync(project.Id, request.Title!.Trim(), cancellationToken))
            return Result<DocumentListItemDto>.Failure(TitleDuplicate());

        // Вид берётся из запроса, иначе — по умолчанию (ПЗ): старый клиент его не передаёт.
        string kind;

        try
        {
            kind = string.IsNullOrWhiteSpace(request.Kind)
                ? DocumentKinds.Default
                : DocumentKinds.ParseOrThrow(request.Kind);
        }
        catch (DomainException exception)
        {
            return Result<DocumentListItemDto>.Failure(Error.FromDomainException(exception));
        }

        var schema = await schemas.GetByCodeAsync(kind, request.SchemaCode!.Trim(), cancellationToken);

        // [fix(audit-2026-12-26-v2)] Приватные схемы (IsPublic = false) недоступны обычным пользователям при создании документа.
        if (schema is not null && !schema.IsPublic)
        {
            var isServiceAdmin = currentUser.Id is { } uid
                                 && users is not null
                                 && (await users.GetByIdAsync(uid, cancellationToken)) is { IsActive: true, IsServiceAdmin: true };
            if (!isServiceAdmin)
                schema = null;
        }

        if (schema is null)
            return Result<DocumentListItemDto>.Failure(Error.Business(
                ErrorCodes.SchemaNotFound,
                $"Версия схемы {request.SchemaCode} для вида {kind} не найдена."));

        var organization = await organizations.GetByIdAsync(membership.OrganizationId, cancellationToken);

        if (organization is null)
            return Result<DocumentListItemDto>.Failure(
                Error.NotFound("Организация", membership.OrganizationId));

        var now = timeProvider.GetUtcNow();

        Document document;

        try
        {
            document = Document.Create(project, organization, schema, request.Title, now.UtcDateTime, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<DocumentListItemDto>.Failure(Error.FromDomainException(exception));
        }

        await documents.AddAsync(document, cancellationToken);

        // Журнал админки показывает, кто и когда завёл документ.
        // Идентификатор проставит БД: запись ссылается на организацию и заголовок.
        audit.Record(
            "Document",
            null,
            AuditAction.Created,
            document.OrganizationId,
            new { document.Title, schemaCode = schema.Code });

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<DocumentListItemDto>.Failure(saved.Error);

        return Result<DocumentListItemDto>.Success(
            Map(new DocumentListItem(document, project.Name, organization.Name, document.UpdatedBy)));
    }

    public Task<Result> ArchiveAsync(long documentId, CancellationToken cancellationToken = default) =>
        ChangeArchiveAsync(documentId, archive: true, cancellationToken);

    public Task<Result> UnarchiveAsync(long documentId, CancellationToken cancellationToken = default) =>
        ChangeArchiveAsync(documentId, archive: false, cancellationToken);

    private async Task<Result> ChangeArchiveAsync(
        long documentId,
        bool archive,
        CancellationToken cancellationToken)
    {
        var access = await ResolveDocumentAsync(documentId, requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result.Failure(access.Error);

        var document = access.Value.Document;

        // Повторное нажатие не ошибка: документ уже в нужном состоянии.
        if (document.IsArchived == archive)
            return Result.Success();

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (archive)
            document.Archive(now, currentUser.Name);
        else
            document.Unarchive(now, currentUser.Name);

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        return saved.IsFailure ? Result.Failure(saved.Error) : Result.Success();
    }

    /// <summary>Документ организации пользователя: для чтения или для изменения.</summary>
    private async Task<Result<(Document Document, ActiveMembership Membership)>> ResolveDocumentAsync(
        long documentId,
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        var access = await ResolveAccessAsync(requireWrite, cancellationToken);
        if (access.IsFailure)
            return Result<(Document, ActiveMembership)>.Failure(access.Error);

        // [fix(audit-2026-12-26)] Безопасная проверка id <= 0 и запрет архивирования soft-deleted документов.
        if (documentId <= 0)
            return Result<(Document, ActiveMembership)>.Failure(Error.NotFound("Документ", documentId));

        var document = await documents.GetForUpdateAsync(documentId, cancellationToken);

        // Чужой документ неотличим от несуществующего: иначе по коду ответа
        // можно перебрать документы других организаций.
        if (document is null || document.OrganizationId != access.Value.OrganizationId || document.IsDeleted)
            return Result<(Document, ActiveMembership)>.Failure(Error.NotFound("Документ", documentId));

        // [fix(audit-2026-12-26-v2)] В архивном проекте запрещено архивировать/разархивировать документы.
        if (requireWrite && document.Project?.IsArchived == true)
            return Result<(Document, ActiveMembership)>.Failure(Error.Business(
                ErrorCodes.ProjectArchived,
                "Нельзя изменять документы в архивном проекте."));

        return Result<(Document, ActiveMembership)>.Success((document, access.Value));
    }

    private async Task<Result<(Project Project, ActiveMembership Membership)>> ResolveProjectAsync(
        long projectId,
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        var access = await ResolveAccessAsync(requireWrite, cancellationToken);
        if (access.IsFailure)
            return Result<(Project, ActiveMembership)>.Failure(access.Error);

        if (projectId <= 0)
            return Result<(Project, ActiveMembership)>.Failure(Error.NotFound("Проект", projectId));

        var project = await projects.GetByIdAsync(projectId, cancellationToken);

        if (project is null || project.OrganizationId != access.Value.OrganizationId)
            return Result<(Project, ActiveMembership)>.Failure(Error.NotFound("Проект", projectId));

        return Result<(Project, ActiveMembership)>.Success((project, access.Value));
    }

    /// <summary>Участие пользователя и его права на чтение или запись.</summary>
    private async Task<Result<ActiveMembership>> ResolveAccessAsync(
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Result<ActiveMembership>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<ActiveMembership>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        if (requireWrite && !membership.CanWrite)
            return Result<ActiveMembership>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Роль не позволяет изменять документы."));

        return Result<ActiveMembership>.Success(membership);
    }

    private static DocumentListItemDto Map(DocumentListItem item) =>
        new(
            item.Document.Id,
            item.Document.ProjectId,
            item.ProjectName,
            item.Document.Title,
            item.OrganizationName,
            item.AuthorName,
            DocumentStatusCodes.ToCode(item.Document.Status),
            item.Document.SchemaVersion?.Code ?? string.Empty,
            item.Document.UpdatedAt,
            item.Document.Kind,
            item.Document.SchemaVersion?.TitleOfKind ?? DocumentKinds.ToTitle(item.Document.Kind) ?? item.Document.Kind);

    /// <summary>Разбор статуса: наружу и внутрь — один и тот же код (<c>has_errors</c>).</summary>
    /// <remarks>
    /// В перечислении имя <c>HasErrors</c>, а в контракте — <c>has_errors</c>.
    /// Разбор терпит оба написания, чтобы список и фильтр не расходились.
    /// </remarks>
    private static DocumentStatus? ParseStatus(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : DocumentStatusCodes.Parse(value);

    private static Error TitleDuplicate() =>
        Error.Business(ErrorCodes.DocumentTitleDuplicate, "Документ с таким заголовком в проекте уже есть.");
}
