using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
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
            query.Search,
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
}

/// <summary>Фильтры админского перечня документов в query-строке.</summary>
/// <param name="Status">Код статуса.</param>
/// <param name="Kind">Код вида документа.</param>
/// <param name="ProjectId">Проект.</param>
/// <param name="Search">Поиск по заголовку (в запросе — <c>q</c>).</param>
/// <param name="Page">Страница, с единицы.</param>
/// <param name="PageSize">Размер страницы.</param>
public sealed record AdminDocumentsQuery(
    string? Status = null,
    string? Kind = null,
    long? ProjectId = null,
    [FromQuery(Name = "q")] string? Search = null,
    int Page = 1,
    int PageSize = 20);
