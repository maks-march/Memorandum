using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Admin;
using Memorandum.Api.Mapping;
using Memorandum.Application.Administration;

namespace Memorandum.Api.Controllers.Admin;

/// <summary>Перечни сервисного администратора: версии схем, документы, организации.</summary>
/// <remarks>
/// Доступ — администратор сервиса: перечни показывают данные всех организаций,
/// включая скрытые версии схем. Остальным ролям отвечает 403.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Tags("Admin")]
public sealed class AdminController(IAdminDirectoryService directoryService) : ControllerBase
{
    /// <summary>Сводные счётчики панели сервисного администратора.</summary>
    [HttpGet("api/v{version:apiVersion}/admin/stats")]
    [ProducesResponseType<Memorandum.Application.Administration.AdminStatsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetStats(CancellationToken cancellationToken)
    {
        var result = await directoryService.GetStatsAsync(cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem(this);
    }

    /// <summary>Все версии схем: скрытые и снятые с публикации тоже.</summary>
    /// <response code="200">Перечень версий.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    [HttpGet("api/v{version:apiVersion}/admin/schema-versions")]
    [ProducesResponseType<IReadOnlyList<AdminSchemaVersionHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetSchemaVersions(CancellationToken cancellationToken)
    {
        var result = await directoryService.GetSchemaVersionsAsync(cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(AdminSchemaVersionHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Документы всех организаций с фильтрами и страницей.</summary>
    /// <remarks>
    /// <c>status</c> — код статуса, <c>kind</c> — код вида документа, <c>projectId</c> —
    /// проект, <c>q</c> — поиск по заголовку. Неизвестный статус или вид — 400
    /// <c>INVALID_FORMAT</c>.
    /// </remarks>
    /// <response code="200">Страница документов.</response>
    /// <response code="400">Неизвестный статус или вид документа.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    [HttpGet("api/v{version:apiVersion}/admin/documents")]
    [ProducesResponseType<AdminDocumentPageHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetDocuments(
        [FromQuery] AdminDocumentsQuery query,
        CancellationToken cancellationToken)
    {
        var request = new AdminDocumentRequest(
            query.Status,
            query.Kind,
            query.ProjectId,
            query.OrganizationId,
            query.SchemaCode,
            query.Search,
            query.Sort,
            query.Page,
            query.PageSize);

        var result = await directoryService.GetDocumentsAsync(request, cancellationToken);

        return result.IsSuccess
            ? Ok(AdminDocumentPageHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Организации со счётчиками сотрудников, проектов и документов.</summary>
    /// <response code="200">Перечень организаций.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    [HttpGet("api/v{version:apiVersion}/admin/organizations")]
    [ProducesResponseType<IReadOnlyList<AdminOrganizationHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetOrganizations(CancellationToken cancellationToken)
    {
        var result = await directoryService.GetOrganizationsAsync(cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(AdminOrganizationHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Все пользователи сервиса с организацией и ролью.</summary>
    /// <remarks>
    /// Фильтры: <c>q</c> — ФИО или адрес, <c>orgId</c> — организация, <c>role</c> — код роли,
    /// <c>isActive</c> — состояние учётной записи. Перечень без страницы: экран показывает
    /// его одной таблицей, а поиск сужает выборку.
    /// </remarks>
    /// <response code="200">Перечень пользователей.</response>
    /// <response code="400">Неизвестная роль.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    [HttpGet("api/v{version:apiVersion}/admin/users")]
    [ProducesResponseType<IReadOnlyList<AdminUserHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] AdminUsersQuery query,
        CancellationToken cancellationToken)
    {
        var request = new AdminUserRequest(query.Search, query.OrganizationId, query.Role, query.IsActive);
        var result = await directoryService.GetUsersAsync(request, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(AdminUserHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Блокировка и разблокировка учётной записи.</summary>
    /// <remarks>
    /// Блокировка не удаляет пользователя: документы и аудит остаются за ним.
    /// Свою учётную запись закрыть нельзя — 409.
    /// </remarks>
    /// <response code="200">Учётная запись после изменения.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="404">Пользователя нет.</response>
    /// <response code="409">Попытка закрыть собственную учётную запись.</response>
    [HttpPatch("api/v{version:apiVersion}/admin/users/{userId:long}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<AdminUserHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetUserActive(
        long userId,
        [FromBody] AdminUserPatchHttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.IsActive is not { } isActive)
            return Problem(
                title: "Ошибка валидации",
                detail: "Поле «isActive» обязательно: true — доступ открыт, false — закрыт.",
                statusCode: StatusCodes.Status400BadRequest);

        var result = await directoryService.SetUserActiveAsync(userId, isActive, cancellationToken);

        return result.IsSuccess
            ? Ok(AdminUserHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Удалить версию схемы.</summary>
    /// <remarks>
    /// Удаление разрешено, пока по версии нет документов и она не выбрана по умолчанию:
    /// иначе 409. Вид уточняет версию, если код есть у нескольких видов.
    /// </remarks>
    /// <response code="204">Версия удалена.</response>
    /// <response code="400">Неизвестный вид документа.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="404">Версии нет.</response>
    /// <response code="409">По версии есть документы или она выбрана по умолчанию.</response>
    [HttpDelete("api/v{version:apiVersion}/admin/schema-versions/{code}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteSchemaVersion(
        string code,
        [FromQuery] string? kind,
        CancellationToken cancellationToken)
    {
        var result = await directoryService.DeleteSchemaVersionAsync(code, kind, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }

    /// <summary>Журнал действий: кто, что и когда сделал.</summary>
    /// <remarks>
    /// Фильтры: <c>entity</c> — тип сущности, <c>entityId</c> — её идентификатор,
    /// <c>userId</c> — автор. Записи идут от новых к старым.
    /// </remarks>
    /// <response code="200">Страница журнала.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    [HttpGet("api/v{version:apiVersion}/admin/audit")]
    [ProducesResponseType<AuditPageHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetAudit(
        [FromQuery] AdminAuditQuery query,
        CancellationToken cancellationToken)
    {
        var request = new AdminAuditRequest(query.Entity, query.EntityId, query.UserId, query.Page, query.PageSize);
        var result = await directoryService.GetAuditAsync(request, cancellationToken);

        return result.IsSuccess
            ? Ok(AuditPageHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Журнал ошибок приложения: уровень, код, путь и число повторов.</summary>
    /// <response code="200">Страница журнала.</response>
    /// <response code="400">Неизвестный уровень.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    [HttpGet("api/v{version:apiVersion}/admin/errors")]
    [ProducesResponseType<AppErrorPageHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetErrors(
        [FromQuery] AdminErrorsQuery query,
        CancellationToken cancellationToken)
    {
        var request = new AdminErrorRequest(query.Level, query.From, query.To, query.Page, query.PageSize);
        var result = await directoryService.GetErrorsAsync(request, cancellationToken);

        return result.IsSuccess
            ? Ok(AppErrorPageHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }
}

/// <summary>Фильтры перечня пользователей.</summary>
/// <param name="OrganizationId">Организация (в запросе — <c>orgId</c>).</param>
/// <param name="Search">Поиск по ФИО и адресу (в запросе — <c>q</c>).</param>
/// <param name="Role">Код роли.</param>
/// <param name="IsActive">Состояние учётной записи.</param>
public sealed record AdminUsersQuery(
    [FromQuery(Name = "orgId")] long? OrganizationId = null,
    [FromQuery(Name = "q")] string? Search = null,
    string? Role = null,
    bool? IsActive = null);

/// <summary>Блокировка учётной записи: единственное правимое поле админки пользователей.</summary>
/// <param name="IsActive"><c>true</c> — доступ открыт, <c>false</c> — закрыт.</param>
public sealed record AdminUserPatchHttpRequest(bool? IsActive = null);

/// <summary>Фильтры журнала действий.</summary>
public sealed record AdminAuditQuery(
    string? Entity = null,
    long? EntityId = null,
    long? UserId = null,
    int Page = 1,
    int PageSize = 20);

/// <summary>Фильтры журнала ошибок.</summary>
public sealed record AdminErrorsQuery(
    string? Level = null,
    DateTime? From = null,
    DateTime? To = null,
    int Page = 1,
    int PageSize = 20);

/// <summary>Фильтры админского перечня документов в query-строке.</summary>
/// <param name="Status">Код статуса.</param>
/// <param name="Kind">Код вида документа.</param>
/// <param name="ProjectId">Проект.</param>
/// <param name="OrganizationId">Организация (в запросе — <c>orgId</c>).</param>
/// <param name="SchemaCode">Код версии схемы.</param>
/// <param name="Search">Поиск по заголовку (в запросе — <c>q</c>).</param>
/// <param name="Sort">Сортировка: title, -title, updatedAt, -updatedAt.</param>
/// <param name="Page">Страница, с единицы.</param>
/// <param name="PageSize">Размер страницы.</param>
public sealed record AdminDocumentsQuery(
    string? Status = null,
    string? Kind = null,
    long? ProjectId = null,
    [FromQuery(Name = "orgId")] long? OrganizationId = null,
    string? SchemaCode = null,
    [FromQuery(Name = "q")] string? Search = null,
    string? Sort = null,
    int Page = 1,
    int PageSize = 20);
