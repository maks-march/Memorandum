using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Organizations;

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
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IAdminDirectoryService
{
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
                DocumentKinds.ToCode(version.Kind),
                DocumentKinds.ToTitle(version.Kind),
                version.EffectiveFrom,
                version.EffectiveTo,
                version.PublishedAt,
                // «Загрузил» — автор публикации комплекта: у версии хранится имя, не id.
                version.UpdatedBy,
                version.IsActive,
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

        var result = await documents.GetAdminPageAsync(
            new DocumentAdminQuery(
                status.Value,
                kind.Value,
                request.ProjectId,
                request.Search,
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
        Guard.PositiveId(userId, "Сотрудник");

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
            DocumentKinds.ToCode(item.Document.Kind),
            DocumentKinds.ToTitle(item.Document.Kind),
            item.Document.UpdatedAt);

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

    /// <summary>Вид документа: неизвестный код — 400, как и у остальных фильтров.</summary>
    private static Result<DocumentKind?> ParseKind(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Result<DocumentKind?>.Success(null);

        return DocumentKinds.ParseCode(value) is { } kind
            ? Result<DocumentKind?>.Success(kind)
            : Result<DocumentKind?>.Failure(Error.Business(
                ErrorCodes.InvalidFormat,
                $"Вид документа «{value}» неизвестен: допустимые — {string.Join(", ", DocumentKinds.All)}."));
    }

    private static string Key(DocumentKind kind, string code) => $"{DocumentKinds.ToCode(kind)}:{code}";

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
