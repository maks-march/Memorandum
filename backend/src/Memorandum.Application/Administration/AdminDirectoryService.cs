using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Admin;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Administration;

/// <summary>
/// Перечни сервисного администратора: версии схем, документы, организации и исключение
/// сотрудника из организации.
/// </summary>
/// <remarks>
/// Доступ проверяется в каждом вызове: перечни показывают данные всех организаций
/// и скрытые версии схем, поэтому роль администратора организации здесь недостаточна.
/// </remarks>
public sealed class AdminDirectoryService(
    ISchemaVersionRepository schemas,
    IDocumentRepository documents,
    IOrganizationRepository organizations,
    IUserRepository users,
    IAdminLogRepository logs,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    SchemaSetCache? schemaSets = null) : IAdminDirectoryService
{
    public async Task<Result<AdminStatsDto>> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);
        if (forbidden is not null) return Result<AdminStatsDto>.Failure(forbidden);

        var organizationItems = await organizations.GetAdminListAsync(cancellationToken);
        var userItems = await users.GetAdminListAsync(null, null, null, null, cancellationToken);
        var schemaItems = await schemas.GetAllAsync(cancellationToken);
        return Result<AdminStatsDto>.Success(new AdminStatsDto(
            organizationItems.Count,
            userItems.Count,
            organizationItems.Sum(item => item.ProjectsCount),
            organizationItems.Sum(item => item.DocumentsCount),
            schemaItems.Count));
    }

    public async Task<Result<IReadOnlyList<AdminSchemaVersionDto>>> GetSchemaVersionsAsync(
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<IReadOnlyList<AdminSchemaVersionDto>>.Failure(forbidden);

        var versions = await schemas.GetAllAsync(cancellationToken);
        var counts = await documents.CountBySchemasAsync(cancellationToken);

        var items = versions
            .Select(version => new AdminSchemaVersionDto(
                version.Code,
                version.Title,
                version.Kind,
                TitleOf(version),
                version.EffectiveFrom,
                version.EffectiveTo,
                version.PublishedAt,
                // «Загрузил» — автор публикации комплекта: у версии хранится имя, не id.
                version.UpdatedBy,
                version.IsActive,
                version.IsDefault,
                version.IsPublic,
                version.RegistryCode,
                version.PublishedAt is not null && version.CompileMessage is null && version.CompiledAt is not null,
                version.CompileMessage,
                counts.GetValueOrDefault(Key(version.Kind, version.Code))))
            .ToArray();

        return Result<IReadOnlyList<AdminSchemaVersionDto>>.Success(items);
    }

    public async Task<Result<AdminDocumentPageDto>> GetDocumentsAsync(
        AdminDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<AdminDocumentPageDto>.Failure(forbidden);

        var status = ParseStatus(request.Status);
        var kind = ParseKind(request.Kind);

        if (status.IsFailure)
            return Result<AdminDocumentPageDto>.Failure(status.Error);

        if (kind.IsFailure)
            return Result<AdminDocumentPageDto>.Failure(kind.Error);

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        var sort = ParseSort(request.Sort);

        if (sort.IsFailure)
            return Result<AdminDocumentPageDto>.Failure(sort.Error);

        var result = await documents.GetAdminPageAsync(
            new DocumentAdminQuery(
                status.Value,
                kind.Value,
                request.ProjectId,
                request.OrganizationId,
                request.SchemaCode,
                request.Search,
                sort.Value,
                page,
                pageSize),
            cancellationToken);

        return Result<AdminDocumentPageDto>.Success(new AdminDocumentPageDto(
            result.Items.Select(ToDto).ToArray(),
            result.Total,
            page,
            pageSize));
    }

    public async Task<Result<IReadOnlyList<AdminOrganizationDto>>> GetOrganizationsAsync(
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<IReadOnlyList<AdminOrganizationDto>>.Failure(forbidden);

        var items = await organizations.GetAdminListAsync(cancellationToken);

        return Result<IReadOnlyList<AdminOrganizationDto>>.Success(items
            .Select(item => new AdminOrganizationDto(
                item.Id,
                item.Name,
                item.AdminName,
                item.IsActive,
                item.MembersCount,
                item.ProjectsCount,
                item.DocumentsCount))
            .ToArray());
    }

    public async Task<Result> RemoveMemberAsync(long userId, CancellationToken cancellationToken = default)
    {
        // [fix(audit-2026-12-26)] Возвращаем 404 вместо 500 при userId <= 0.
        if (userId <= 0)
            return Result.Failure(Error.NotFound("Сотрудник организации", userId));

        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result.Failure(forbidden);

        var user = await users.GetTrackedAsync(userId, cancellationToken);

        if (user is null || user.ActiveOrganizationId is not { } organizationId)
            return Result.Failure(Error.NotFound("Сотрудник организации", userId));

        var organization = await organizations.GetForUpdateAsync(organizationId, cancellationToken);

        if (organization is null)
            return Result.Failure(Error.NotFound("Организация", organizationId));

        if (organization.Memberships.All(member => !member.IsActive || member.UserId != userId))
            return Result.Failure(Error.NotFound("Сотрудник организации", userId));

        try
        {
            organization.RemoveMember(userId, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);

            // Пользователь остался без организации: текущая организация сбрасывается,
            // иначе следующий вход вёл бы в организацию, где он больше не участвует.
            user.SetActiveOrganization((long?)null, timeProvider.GetUtcNow().UtcDateTime, currentUser.Name);
        }
        catch (DomainException exception)
        {
            return Result.Failure(Error.FromDomainException(exception));
        }

        // Сохранение возвращает свой результат без значения: вызывающему нужен только факт.
        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        return saved.IsSuccess ? Result.Success() : Result.Failure(saved.Error);
    }

    public async Task<Result<IReadOnlyList<AdminUserDto>>> GetUsersAsync(
        AdminUserRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<IReadOnlyList<AdminUserDto>>.Failure(forbidden);

        var role = ParseRole(request.Role);

        if (role.IsFailure)
            return Result<IReadOnlyList<AdminUserDto>>.Failure(role.Error);

        var items = await users.GetAdminListAsync(
            request.Search,
            request.OrganizationId,
            role.Value,
            request.IsActive,
            cancellationToken);

        return Result<IReadOnlyList<AdminUserDto>>.Success(items
            .Select(item => new AdminUserDto(
                item.Id,
                item.FullName,
                item.Email,
                item.OrganizationId,
                item.OrganizationName,
                item.Role,
                item.IsActive,
                item.IsServiceAdmin,
                item.CreatedAt))
            .ToArray());
    }

    public async Task<Result<AdminUserDto>> SetUserActiveAsync(
        long userId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        // [fix(audit-2026-12-26)] Возвращаем 404 вместо 500 при userId <= 0.
        if (userId <= 0)
            return Result<AdminUserDto>.Failure(Error.NotFound("Пользователь", userId));

        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<AdminUserDto>.Failure(forbidden);

        // Свою же учётную запись закрыть нельзя: админка осталась бы без администратора.
        if (userId == currentUser.Id)
            return Result<AdminUserDto>.Failure(Error.Business(
                ErrorCodes.ReferenceInUse,
                "Нельзя закрыть доступ собственной учётной записи."));

        var user = await users.GetTrackedAsync(userId, cancellationToken);

        if (user is null)
            return Result<AdminUserDto>.Failure(Error.NotFound("Пользователь", userId));

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (isActive)
            user.Activate(now, currentUser.Name);
        else
            user.Deactivate(now, currentUser.Name);

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        if (saved.IsFailure)
            return Result<AdminUserDto>.Failure(saved.Error);

        // [fix(audit-2026-12-26-v2)] Загружаем строку одного пользователя по email вместо выгрузки всей таблицы users.
        var items = await users.GetAdminListAsync(user.Email, null, null, null, cancellationToken);
        var item = items.First(entry => entry.Id == userId);

        return Result<AdminUserDto>.Success(new AdminUserDto(
            item.Id,
            item.FullName,
            item.Email,
            item.OrganizationId,
            item.OrganizationName,
            item.Role,
            item.IsActive,
            item.IsServiceAdmin,
            item.CreatedAt));
    }

    public async Task<Result> DeleteSchemaVersionAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result.Failure(forbidden);

        var found = await ResolveSchemaAsync(code, kind, cancellationToken);

        if (found.IsFailure)
            return Result.Failure(found.Error);

        var version = found.Value;

        if (version.PackageFiles.Count > 0 || version.PublishedAt is not null)
        {
            // Опубликованный комплект неизменяем: удалять его можно только пустым.
            if (await documents.CountBySchemaAsync(version.Kind, version.Code, cancellationToken) > 0)
                return Result.Failure(Error.Business(
                    ErrorCodes.SchemaInUse,
                    $"По версии {version.Code} заполняются документы: удаление запрещено."));
        }

        try
        {
            version.EnsureDeletable(
                await documents.CountBySchemaAsync(version.Kind, version.Code, cancellationToken));
        }
        catch (DomainException exception)
        {
            return Result.Failure(Error.FromDomainException(exception));
        }

        // [fix(audit-2026-12-26)] Нельзя удалять схему, если у активных документов остались проверки/XML-артефакты по ней.
        if (await schemas.HasActiveDocumentChecksAsync(version.Id, cancellationToken))
            return Result.Failure(Error.Business(
                ErrorCodes.SchemaInUse,
                $"По версии {version.Code} есть сохранённые проверки активных документов: удаление запрещено."));

        // [fix(backend-schema-delete)] + [fix(audit-2026-12-26)] Выполняем очистку soft-deleted ссылок и удаление схемы
        // атомарно: используем SaveChangesAsync внутри ExecuteInTransactionAsync, чтобы при сбое откатывалась вся транзакция.
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                await schemas.PurgeDeletedReferencesAsync(version.Id, token);
                schemas.Remove(version);
                await unitOfWork.SaveChangesAsync(token);
                return true;
            }, cancellationToken);
        }
        catch (DomainException exception)
        {
            return Result.Failure(Error.FromDomainException(exception));
        }

        schemaSets?.Invalidate(version.Code, version.Kind);
        return Result.Success();
    }

    public async Task<Result<AdminPageDto<AdminAuditEntryDto>>> GetAuditAsync(
        AdminAuditRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<AdminPageDto<AdminAuditEntryDto>>.Failure(forbidden);

        var (page, pageSize) = Page(request.Page, request.PageSize);

        var result = await logs.GetAuditAsync(
            request.Entity,
            request.EntityId,
            request.UserId,
            page,
            pageSize,
            cancellationToken);

        return Result<AdminPageDto<AdminAuditEntryDto>>.Success(new AdminPageDto<AdminAuditEntryDto>(
            result.Items
                .Select(item => new AdminAuditEntryDto(
                    item.Entry.Id,
                    item.Entry.Entity,
                    item.Entry.EntityId,
                    item.Entry.Action,
                    item.UserName,
                    item.OrganizationName,
                    item.Entry.CreatedAt,
                    item.Entry.PayloadJson))
                .ToArray(),
            result.Total,
            page,
            pageSize));
    }

    public async Task<Result<AdminPageDto<AdminErrorDto>>> GetErrorsAsync(
        AdminErrorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var forbidden = await EnsureServiceAdminAsync(cancellationToken);

        if (forbidden is not null)
            return Result<AdminPageDto<AdminErrorDto>>.Failure(forbidden);

        var level = ParseLevel(request.Level);

        if (level.IsFailure)
            return Result<AdminPageDto<AdminErrorDto>>.Failure(level.Error);

        var (page, pageSize) = Page(request.Page, request.PageSize);

        var result = await logs.GetErrorsAsync(
            level.Value,
            request.From,
            request.To,
            page,
            pageSize,
            cancellationToken);

        return Result<AdminPageDto<AdminErrorDto>>.Success(new AdminPageDto<AdminErrorDto>(
            result.Items
                .Select(error => new AdminErrorDto(
                    error.Id,
                    error.Level.ToString(),
                    error.Code,
                    error.Message,
                    error.Path,
                    error.TraceId,
                    error.RepeatCount,
                    error.LastOccurredAt ?? error.CreatedAt))
                .ToArray(),
            result.Total,
            page,
            pageSize));
    }

    /// <summary>Версия по коду с комплектом: удаление решает по файлам и документам.</summary>
    private async Task<Result<SchemaVersion>> ResolveSchemaAsync(
        string code,
        string? kind,
        CancellationToken cancellationToken)
    {
        var normalized = code?.Trim() ?? string.Empty;

        if (normalized.Length == 0)
            return Result<SchemaVersion>.Failure(Error.Business(
                ErrorCodes.Validation,
                "Код версии схемы обязателен."));

        string target;

        try
        {
            target = string.IsNullOrWhiteSpace(kind)
                ? DocumentKinds.Default
                : DocumentKinds.ParseOrThrow(kind);
        }
        catch (DomainException exception)
        {
            return Result<SchemaVersion>.Failure(Error.FromDomainException(exception));
        }

        var version = await schemas.GetWithPackageAsync(target, normalized, cancellationToken);

        return version is null
            ? Result<SchemaVersion>.Failure(Error.NotFound("Версия схемы", normalized))
            : Result<SchemaVersion>.Success(version);
    }

    /// <summary>Роль кодом домена: перечень ролей один — тот, что в приглашениях.</summary>
    private static Result<string?> ParseRole(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Result<string?>.Success(null);

        // [fix(audit-2026-12-26-v2)] Enum.IsDefined отклоняет произвольные числовые строки ("999").
        return Enum.TryParse<OrganizationRole>(value, ignoreCase: true, out var role) && Enum.IsDefined(role)
            ? Result<string?>.Success(role.ToString())
            : Result<string?>.Failure(Error.Business(
                ErrorCodes.InvalidFormat,
                $"Роль «{value}» неизвестна: допустимые — {string.Join(", ", Enum.GetNames<OrganizationRole>())}."));
    }

    /// <summary>Уровень ошибки: <c>Warning</c>, <c>Error</c> или <c>Fatal</c>.</summary>
    private static Result<AppErrorLevel?> ParseLevel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Result<AppErrorLevel?>.Success(null);

        return Enum.TryParse<AppErrorLevel>(value, ignoreCase: true, out var level) && Enum.IsDefined(level)
            ? Result<AppErrorLevel?>.Success(level)
            : Result<AppErrorLevel?>.Failure(Error.Business(
                ErrorCodes.InvalidFormat,
                $"Уровень «{value}» неизвестен: допустимые — {string.Join(", ", Enum.GetNames<AppErrorLevel>())}."));
    }

    /// <summary>Страница и размер: размер ограничен, чтобы журнал не выгружался целиком.</summary>
    private static (int Page, int PageSize) Page(int page, int pageSize) =>
        (Math.Max(1, page), Math.Clamp(pageSize, 1, 100));

    private static AdminDocumentDto ToDto(DocumentListItem item) =>
        new(
            item.Document.Id,
            item.Document.ProjectId,
            item.ProjectName,
            item.OrganizationName,
            item.Document.Title,
            item.AuthorName,
            DocumentStatusCodes.ToCode(item.Document.Status),
            item.Document.SchemaVersion?.Code ?? string.Empty,
            item.Document.Kind,
            item.Document.SchemaVersion?.TitleOfKind ?? DocumentKinds.ToTitle(item.Document.Kind) ?? item.Document.Kind,
            item.Document.UpdatedAt,
            item.Document.OrganizationId);

    /// <summary>Код статуса: наружу и в фильтре одно написание (<c>has_errors</c>).</summary>
    private static Result<DocumentStatus?> ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Result<DocumentStatus?>.Success(null);

        return DocumentStatusCodes.TryParse(value, out var status)
            ? Result<DocumentStatus?>.Success(status)
            : Result<DocumentStatus?>.Failure(Error.Business(
                ErrorCodes.InvalidFormat,
                $"Статус «{value}» неизвестен: допустимые — {string.Join(", ", DocumentStatusCodes.AllCodes)}."));
    }

    /// <summary>
    /// Коды сортировки фронта — это имя колонки с направлением: неизвестный код
    /// отвергается, иначе список молча вернулся бы в порядке по умолчанию.
    /// </summary>
    private static Result<AdminSort> ParseSort(string? value) => value switch
    {
        null or "" => Result<AdminSort>.Success(AdminSort.LastUpdatedFirst),
        "-updatedAt" => Result<AdminSort>.Success(AdminSort.LastUpdatedFirst),
        "updatedAt" => Result<AdminSort>.Success(AdminSort.LastUpdatedLast),
        "title" => Result<AdminSort>.Success(AdminSort.TitleFirst),
        "-title" => Result<AdminSort>.Success(AdminSort.TitleLast),
        _ => Result<AdminSort>.Failure(Error.Business(
            ErrorCodes.InvalidFormat,
            $"Сортировка «{value}» неизвестна: допустимые — title, -title, updatedAt, -updatedAt.")),
    };

    /// <summary>Вид документа: код неверной формы — 400, как и у остальных фильтров.</summary>
    private static Result<string?> ParseKind(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Result<string?>.Success(null);

        return DocumentKinds.ParseCode(value) is { } kind
            ? Result<string?>.Success(kind)
            : Result<string?>.Failure(Error.Business(
                ErrorCodes.InvalidFormat,
                $"Вид документа «{value}»: код — строчная латиница, цифры и дефис, "
                + $"от 3 до {DocumentKinds.CodeMaxLength} символов."));
    }

    /// <summary>Название вида: сохранённое у версии, иначе — встроенное, иначе код.</summary>
    private static string TitleOf(SchemaVersion version) => version.TitleOfKind;

    private static string Key(string kind, string code) => $"{kind}:{code}";

    private async Task<Error?> EnsureServiceAdminAsync(CancellationToken cancellationToken)
    {
        if (currentUser.Id is not { } userId)
            return Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход.");

        var user = await users.GetTrackedAsync(userId, cancellationToken);

        if (user is null)
            return Error.NotFound("Пользователь", userId);

        if (!user.IsActive)
            return Error.Business(ErrorCodes.UserInactive, "Учётная запись заблокирована.");

        return user.IsServiceAdmin
            ? null
            : Error.Forbidden("Перечни админки доступны администратору сервиса.");
    }
}
