using FluentValidation;

using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Projects.Models;
using Memorandum.Application.Projects.Validators;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;

namespace Memorandum.Application.Projects;

/// <summary>
/// Изменение проектов организации: создание, правка карточки, ответственный, архив.
/// </summary>
/// <remarks>
/// Правила доступа те же, что у чтения: работать с проектами может администратор
/// организации и редактор. Чужой проект неотличим от несуществующего — 404,
/// иначе по коду ответа можно перебрать проекты других организаций.
/// </remarks>
public sealed class ProjectCardService(
    IProjectRepository projects,
    IOrganizationRepository organizations,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IValidator<ProjectEditRequestFields> editValidator) : IProjectCardService
{
    public async Task<Result<ProjectDetailsDto>> CreateAsync(
        CreateProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAccessAsync(requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<ProjectDetailsDto>.Failure(access.Error);

        var membership = access.Value;

        var validation = await editValidator.ValidateAsync(
            ProjectEditValidator.Fields(
                request.Name,
                request.ObjectName,
                request.WorkType,
                request.ObjectKind,
                request.AddressText,
                request.Code,
                request.OktmoName,
                request.ResponsibleUserId),
            cancellationToken);

        if (!validation.IsValid)
            return Result<ProjectDetailsDto>.Failure(validation.ToError());

        var name = request.Name!.Trim();

        if (await projects.HasNameAsync(membership.OrganizationId, name, cancellationToken: cancellationToken))
            return Result<ProjectDetailsDto>.Failure(NameDuplicate(name));

        var organization = await organizations.GetByIdAsync(membership.OrganizationId, cancellationToken);

        if (organization is null)
            return Result<ProjectDetailsDto>.Failure(Error.NotFound("Организация", membership.OrganizationId));

        var now = timeProvider.GetUtcNow().UtcDateTime;

        Project project;

        try
        {
            project = Project.Create(
                organization,
                name,
                request.ObjectName,
                ParseWorkType(request.WorkType),
                ParseObjectKind(request.ObjectKind),
                now,
                request.AddressText,
                request.Code,
                request.RegionCode,
                request.OktmoCode,
                request.OktmoName,
                currentUser.Name);

            // Создатель сразу становится участником: иначе ответственного
            // не из кого выбрать, а правка требует участия в проекте.
            project.AddMember(currentUser.Id!.Value, organization.Id, now, currentUser.Name);

            if (request.ResponsibleUserId is { } responsibleId)
            {
                await EnsureMemberCandidateAsync(project, organization.Id, responsibleId, cancellationToken);
                project.AssignResponsible(responsibleId, now, currentUser.Name);
            }
        }
        catch (DomainException exception)
        {
            return Result<ProjectDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        await projects.AddAsync(project, cancellationToken);

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<ProjectDetailsDto>.Failure(saved.Error);

        return await DetailsAsync(project, cancellationToken);
    }

    public async Task<Result<ProjectDetailsDto>> UpdateAsync(
        long projectId,
        UpdateProjectRequest request,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAccessAsync(requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<ProjectDetailsDto>.Failure(access.Error);

        var membership = access.Value;
        var project = await FindProjectAsync(projectId, membership.OrganizationId, cancellationToken);

        if (project.IsFailure)
            return Result<ProjectDetailsDto>.Failure(project.Error);

        var target = project.Value;

        // Правка частичная: незаданное поле остаётся прежним, поэтому в проверку
        // уходит уже сведённый набор значений.
        var merged = Merge(target, request);

        var validation = await editValidator.ValidateAsync(
            ProjectEditValidator.Fields(
                merged.Name,
                merged.ObjectName,
                merged.WorkType,
                merged.ObjectKind,
                merged.AddressText,
                merged.Code,
                merged.OktmoName,
                request.ResponsibleUserId),
            cancellationToken);

        if (!validation.IsValid)
            return Result<ProjectDetailsDto>.Failure(validation.ToError());

        if (merged.Name is { } name
            && !string.Equals(name, target.Name, StringComparison.Ordinal)
            && await projects.HasNameAsync(membership.OrganizationId, name, target.Id, cancellationToken))
            return Result<ProjectDetailsDto>.Failure(NameDuplicate(name));

        var organization = await organizations.GetByIdAsync(membership.OrganizationId, cancellationToken);

        if (organization is null)
            return Result<ProjectDetailsDto>.Failure(Error.NotFound("Организация", membership.OrganizationId));

        var now = timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            target.Update(
                organization,
                merged.Name,
                merged.ObjectName,
                ParseWorkType(merged.WorkType),
                ParseObjectKind(merged.ObjectKind),
                now,
                merged.AddressText,
                merged.Code,
                merged.RegionCode,
                merged.OktmoCode,
                merged.OktmoName,
                currentUser.Name);

            // Ответственный меняется только явно переданным значением: иначе
            // правка адреса снимала бы назначение.
            if (request.ResponsibleUserId is { } responsibleId)
            {
                await EnsureMemberCandidateAsync(target, organization.Id, responsibleId, cancellationToken);
                target.AssignResponsible(responsibleId, now, currentUser.Name);
            }
        }
        catch (DomainException exception)
        {
            return Result<ProjectDetailsDto>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<ProjectDetailsDto>.Failure(saved.Error);

        return await DetailsAsync(target, cancellationToken);
    }

    public Task<Result<ProjectDetailsDto>> ArchiveAsync(
        long projectId,
        CancellationToken cancellationToken = default) =>
        ChangeArchiveAsync(projectId, archive: true, cancellationToken);

    public Task<Result<ProjectDetailsDto>> UnarchiveAsync(
        long projectId,
        CancellationToken cancellationToken = default) =>
        ChangeArchiveAsync(projectId, archive: false, cancellationToken);

    private async Task<Result<ProjectDetailsDto>> ChangeArchiveAsync(
        long projectId,
        bool archive,
        CancellationToken cancellationToken)
    {
        var access = await ResolveAccessAsync(requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<ProjectDetailsDto>.Failure(access.Error);

        var membership = access.Value;
        var project = await FindProjectAsync(projectId, membership.OrganizationId, cancellationToken);

        if (project.IsFailure)
            return Result<ProjectDetailsDto>.Failure(project.Error);

        var target = project.Value;

        // Повторное нажатие не ошибка: проект уже в нужном состоянии.
        if (target.IsArchived == archive)
            return await DetailsAsync(target, cancellationToken);

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (archive)
            target.Archive(now, currentUser.Name);
        else
            target.Restore(now, currentUser.Name);

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        return saved.IsFailure
            ? Result<ProjectDetailsDto>.Failure(saved.Error)
            : await DetailsAsync(target, cancellationToken);
    }

    /// <summary>Проект организации пользователя; чужой проект — 404.</summary>
    private async Task<Result<Project>> FindProjectAsync(
        long projectId,
        long organizationId,
        CancellationToken cancellationToken)
    {
        // [fix(audit-2026-12-26)] Возвращаем 404 вместо 500 при projectId <= 0.
        if (projectId <= 0)
            return Result<Project>.Failure(Error.NotFound("Проект", projectId));

        var project = await projects.GetForUpdateAsync(projectId, cancellationToken);

        return project is null || project.OrganizationId != organizationId
            ? Result<Project>.Failure(Error.NotFound("Проект", projectId))
            : Result<Project>.Success(project);
    }

    /// <summary>Карточка проекта и счётчики — тем же представлением, что у чтения.</summary>
    private async Task<Result<ProjectDetailsDto>> DetailsAsync(Project project, CancellationToken cancellationToken)
    {
        var counts = await CountAsync(project.Id, cancellationToken);
        var names = project.ResponsibleUserId is { } responsibleId
            ? await users.GetFullNamesAsync([responsibleId], cancellationToken)
            : new Dictionary<long, string>();

        var responsible = project.ResponsibleUserId is { } id && names.TryGetValue(id, out var fullName)
            ? new ProjectResponsibleDto(id, fullName)
            : null;

        var item = new ProjectListItemDto(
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
            responsible,
            project.IsArchived,
            counts.Total,
            project.CreatedAt);

        return Result<ProjectDetailsDto>.Success(new ProjectDetailsDto(item, counts));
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

    /// <summary>Ответственным можно назначить только активного сотрудника организации.</summary>
    private async Task EnsureMemberCandidateAsync(
        Project project,
        long organizationId,
        long userId,
        CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(userId, cancellationToken);

        if (user is null || !user.IsActive)
            throw new Domain.Common.ValidationException(ErrorCodes.ProjectMemberRequired, "Сотрудник не найден или заблокирован.");

        // Участники проекта — сотрудники организации проекта: проект не должен
        // ссылаться на человека из чужой организации.
        if (user.ActiveOrganizationId != organizationId)
            throw new Domain.Common.ValidationException(
                ErrorCodes.OrganizationMismatch,
                "Ответственный должен состоять в организации проекта.");

        // Создатель уже добавлен участником: повторное добавление — конфликт домена,
        // а назначение себя ответственным — обычное дело.
        if (!project.HasMember(userId))
            project.AddMember(userId, organizationId, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);
    }

    /// <summary>Сведение частичной правки с текущими значениями проекта.</summary>
    private static UpdateProjectRequest Merge(Project project, UpdateProjectRequest request) =>
        new(
            request.Name ?? project.Name,
            request.ObjectName ?? project.ObjectName,
            request.WorkType ?? project.WorkType.ToString(),
            request.ObjectKind ?? project.ObjectKind.ToString(),
            request.AddressText ?? project.AddressText,
            request.Code ?? project.Code,
            request.RegionCode ?? project.RegionCode,
            request.OktmoCode ?? project.OktmoCode,
            request.OktmoName ?? project.OktmoName,
            request.ResponsibleUserId);

    /// <summary>Участие пользователя и право на изменение проектов.</summary>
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
                Error.Business(ErrorCodes.Forbidden, "Роль не позволяет изменять проекты."));

        return Result<ActiveMembership>.Success(membership);
    }

    private static WorkType ParseWorkType(string? value) =>
        Enum.TryParse<WorkType>(value, ignoreCase: true, out var workType) && Enum.IsDefined(workType)
            ? workType
            : throw ProjectKinds.InvalidWorkType();

    private static ObjectKind ParseObjectKind(string? value) =>
        Enum.TryParse<ObjectKind>(value, ignoreCase: true, out var objectKind) && Enum.IsDefined(objectKind)
            ? objectKind
            : throw ProjectKinds.InvalidObjectKind();

    private static Error NameDuplicate(string name) =>
        Error.Business(ErrorCodes.ReferenceInUse, $"Проект «{name}» в организации уже есть.");

    public async Task<Result> DeleteAsync(long projectId, CancellationToken cancellationToken = default)
    {
        var access = await ResolveAccessAsync(requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result.Failure(access.Error);

        var membership = access.Value;
        // [fix(audit-2026-12-26-v2)] По ТЗ и docs/api.md §3/§14 удаление проекта доступно только администратору организации (OrgAdmin).
        if (!membership.IsOrgAdmin)
            return Result.Failure(Error.Forbidden("Удалять проекты может только администратор организации."));

        var project = await FindProjectAsync(projectId, membership.OrganizationId, cancellationToken);

        if (project.IsFailure)
            return Result.Failure(project.Error);

        // Документы хранят версии, проверки и XML: удалять их вместе с проектом
        // значит терять следы экспертизы. Сначала документы, потом проект.
        // [fix(audit-2026-12-26)] Учитываем и soft-deleted документы, чтобы DELETE проекта не уничтожил их каскадом.
        var documents = await projects.CountDocumentsAsync(projectId, cancellationToken: cancellationToken, includeDeleted: true);

        if (documents > 0)
            return Result.Failure(Error.Business(
                ErrorCodes.ProjectHasDocuments,
                $"В проекте {documents} документ(ов): удалите их или отправьте проект в архив."));

        projects.Remove(project.Value);

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);
        return saved.IsFailure ? Result.Failure(saved.Error) : Result.Success();
    }

    public async Task<Result<IReadOnlyList<ProjectMemberDto>>> GetMembersAsync(
        long projectId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAccessAsync(requireWrite: false, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(access.Error);

        var project = await FindProjectAsync(projectId, access.Value.OrganizationId, cancellationToken);

        return project.IsFailure
            ? Result<IReadOnlyList<ProjectMemberDto>>.Failure(project.Error)
            : Result<IReadOnlyList<ProjectMemberDto>>.Success(
                await ToMembersAsync(project.Value, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<ProjectMemberDto>>> AddMemberAsync(
        long projectId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAccessAsync(requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(access.Error);

        var organizationId = access.Value.OrganizationId;
        var project = await FindProjectAsync(projectId, organizationId, cancellationToken);

        if (project.IsFailure)
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(project.Error);

        var target = project.Value;

        // Явное добавление уже добавленного — конфликт: клиент должен видеть,
        // что действие не изменило состав участников.
        if (target.HasMember(userId))
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(Error.Business(
                ErrorCodes.MemberAlreadyExists,
                "Сотрудник уже участвует в проекте."));

        try
        {
            // Проверка «сотрудник той же организации» — в домене, повторно не пишем.
            await EnsureMemberCandidateAsync(target, organizationId, userId, cancellationToken);
        }
        catch (DomainException exception)
        {
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<IReadOnlyList<ProjectMemberDto>>.Failure(saved.Error)
            : Result<IReadOnlyList<ProjectMemberDto>>.Success(await ToMembersAsync(target, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<ProjectMemberDto>>> RemoveMemberAsync(
        long projectId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        var access = await ResolveAccessAsync(requireWrite: true, cancellationToken);
        if (access.IsFailure)
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(access.Error);

        var project = await FindProjectAsync(projectId, access.Value.OrganizationId, cancellationToken);

        if (project.IsFailure)
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(project.Error);

        var target = project.Value;

        try
        {
            // Выбывший ответственный перестаёт быть ответственным — это правило домена.
            target.RemoveMember(userId, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result<IReadOnlyList<ProjectMemberDto>>.Failure(Error.FromDomainException(exception));
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsFailure
            ? Result<IReadOnlyList<ProjectMemberDto>>.Failure(saved.Error)
            : Result<IReadOnlyList<ProjectMemberDto>>.Success(await ToMembersAsync(target, cancellationToken));
    }

    /// <summary>Участники проекта с ФИО и ролями — одним запросом к пользователям.</summary>
    private async Task<IReadOnlyList<ProjectMemberDto>> ToMembersAsync(
        Project project,
        CancellationToken cancellationToken)
    {
        var active = project.Members.Where(member => member.IsActive).ToArray();

        if (active.Length == 0)
            return [];

        var names = await users.GetFullNamesAsync(
            active.Select(member => member.UserId).Distinct().ToArray(),
            cancellationToken);

        var roles = await organizations.GetRolesAsync(
            project.OrganizationId,
            names.Keys.ToArray(),
            cancellationToken);

        return active
            .Select(member => new ProjectMemberDto(
                member.UserId,
                names.TryGetValue(member.UserId, out var name) ? name : string.Empty,
                roles.TryGetValue(member.UserId, out var role) ? role.ToString() : string.Empty,
                project.ResponsibleUserId == member.UserId))
            .OrderBy(member => member.FullName, StringComparer.CurrentCulture)
            .ToArray();
    }
}
