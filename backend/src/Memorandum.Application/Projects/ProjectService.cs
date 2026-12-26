using FluentValidation;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Projects.Models;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Users;

namespace Memorandum.Application.Projects;

public sealed class ProjectService(
    IProjectRepository projects,
    IOrganizationRepository organizations,
    IUserRepository users,
    ICurrentUser currentUser,
    IValidator<ProjectPageRequest> pageValidator) : IProjectService
{
    public async Task<Result<ProjectPageDto>> GetPageAsync(
        ProjectPageRequest request,
        CancellationToken cancellationToken = default)
    {
        var validation = await pageValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result<ProjectPageDto>.Failure(validation.ToError());

        if (currentUser.Id is not { } userId)
            return Result<ProjectPageDto>.Failure(Required());

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<ProjectPageDto>.Failure(NoOrganization());

        if (!membership.CanRead)
            return Result<ProjectPageDto>.Failure(Forbidden("Роль не позволяет просматривать проекты."));

        var query = new ProjectQuery(
            request.Search,
            request.Archived,
            request.ResponsibleId,
            ParseWorkType(request.WorkType),
            request.Page,
            request.PageSize);

        var page = await projects.GetPageAsync(membership.OrganizationId, query, cancellationToken);
        var items = await MapAsync(page.Items, cancellationToken);

        return Result<ProjectPageDto>.Success(
            new ProjectPageDto(items, page.Total, request.Page, request.PageSize));
    }

    public async Task<Result<ProjectDetailsDto>> GetDetailsAsync(
        long projectId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(projectId, cancellationToken);
        if (access.IsFailure)
            return Result<ProjectDetailsDto>.Failure(access.Error);

        var (project, membership) = access.Value;

        if (!membership.CanRead)
            return Result<ProjectDetailsDto>.Failure(Forbidden("Роль не позволяет просматривать проекты."));

        var counts = await CountAsync(projectId, cancellationToken);
        var item = await MapAsync(project, counts.Total, cancellationToken);

        return Result<ProjectDetailsDto>.Success(new ProjectDetailsDto(item, counts));
    }

    public async Task<Result<ProjectDocumentsCountDto>> GetDocumentsCountAsync(
        long projectId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAsync(projectId, cancellationToken);
        if (access.IsFailure)
            return Result<ProjectDocumentsCountDto>.Failure(access.Error);

        return access.Value.Membership.CanRead
            ? Result<ProjectDocumentsCountDto>.Success(await CountAsync(projectId, cancellationToken))
            : Result<ProjectDocumentsCountDto>.Failure(Forbidden("Роль не позволяет просматривать документы."));
    }

    /// <summary>Проект организации пользователя или ошибка доступа.</summary>
    private async Task<Result<(Project Project, ActiveMembership Membership)>> ResolveAsync(
        long projectId,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Result<(Project, ActiveMembership)>.Failure(Required());

        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<(Project, ActiveMembership)>.Failure(NoOrganization());

        // [fix(audit-2026-12-26)] Возвращаем 404 вместо 500 при projectId <= 0.
        if (projectId <= 0)
            return Result<(Project, ActiveMembership)>.Failure(Error.NotFound("Проект", projectId));

        var project = await projects.GetByIdAsync(projectId, cancellationToken);

        // Чужой проект неотличим от несуществующего: иначе по коду ответа
        // можно перебрать проекты других организаций.
        if (project is null || project.OrganizationId != membership.OrganizationId)
            return Result<(Project, ActiveMembership)>.Failure(
                Error.NotFound("Проект", projectId));

        return Result<(Project, ActiveMembership)>.Success((project, membership));
    }

    private async Task<ProjectDocumentsCountDto> CountAsync(long projectId, CancellationToken cancellationToken)
    {
        // [fix(audit-2026-12-26-v2)] 1 запрос GROUP BY вместо 5 COUNT(*).
        var byStatus = await projects.CountDocumentsByStatusAsync(projectId, cancellationToken);
        var draft = byStatus.GetValueOrDefault(DocumentStatus.Draft);
        var verified = byStatus.GetValueOrDefault(DocumentStatus.Verified);
        var hasErrors = byStatus.GetValueOrDefault(DocumentStatus.HasErrors);
        var archived = byStatus.GetValueOrDefault(DocumentStatus.Archived);
        var total = draft + verified + hasErrors + archived;

        return new ProjectDocumentsCountDto(total, draft, verified, hasErrors, archived);
    }

    private async Task<IReadOnlyList<ProjectListItemDto>> MapAsync(
        IReadOnlyList<ProjectListItem> items,
        CancellationToken cancellationToken)
    {
        var responsibleIds = items
            .Select(item => item.Project.ResponsibleUserId)
            .OfType<long>()
            .Distinct()
            .ToArray();

        // Имена ответственных — одним запросом: иначе на строку приходится по запросу.
        var names = responsibleIds.Length == 0
            ? new Dictionary<long, string>()
            : await users.GetFullNamesAsync(responsibleIds, cancellationToken);

        return items
            .Select(item => Map(item.Project, item.DocumentsCount, names))
            .ToArray();
    }

    private async Task<ProjectListItemDto> MapAsync(
        Project project,
        int documentsCount,
        CancellationToken cancellationToken)
    {
        var names = project.ResponsibleUserId is { } responsibleId
            ? await users.GetFullNamesAsync([responsibleId], cancellationToken)
            : new Dictionary<long, string>();

        return Map(project, documentsCount, names);
    }

    private static ProjectListItemDto Map(
        Project project,
        int documentsCount,
        IReadOnlyDictionary<long, string> names) =>
        new(
            project.Id,
            project.Name,
            project.ObjectName,
            project.WorkType.ToString(),
            project.ObjectKind.ToString(),
            project.AddressText,
            project.RegionCode,
            project.OktmoCode,
            project.OktmoName,
            project.Code,
            project.ResponsibleUserId is { } id && names.TryGetValue(id, out var fullName)
                ? new ProjectResponsibleDto(id, fullName)
                : null,
            project.IsArchived,
            documentsCount,
            project.CreatedAt);

    /// <summary>Разбор вида работ: неизвестный код — ошибка валидации, а не 500.</summary>
    /// <remarks>
    /// Валидатор проверяет только известные значения, поэтому сюда попадают
    /// либо код из перечисления, либо пустая строка («все виды работ»).
    /// </remarks>
    private static WorkType? ParseWorkType(string? value) =>
        string.IsNullOrWhiteSpace(value)
        || !Enum.TryParse<WorkType>(value, ignoreCase: true, out var workType)
        || !Enum.IsDefined(workType)
            ? null
            : workType;

    private static Error Required() =>
        Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход.");

    private static Error NoOrganization() =>
        Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации.");

    private static Error Forbidden(string message) => Error.Business(ErrorCodes.Forbidden, message);
}
