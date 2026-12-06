using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Api.Mapping;
using Memorandum.Application.Projects;

namespace Memorandum.Api.Controllers.Projects;

/// <summary>Проекты организации пользователя.</summary>
/// <remarks>
/// Организация берётся из участия вошедшего пользователя, а не из запроса:
/// чужие проекты недоступны ни при каком наборе параметров.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/projects")]
[Tags("Projects")]
[Authorize]
public sealed class ProjectsController(IProjectService projectService) : ControllerBase
{
    /// <summary>Список проектов организации.</summary>
    /// <remarks>
    /// Поиск ищет по названию проекта и объекта; без <c>archived</c> возвращаются
    /// все проекты, <c>archived=true</c> — только архивные.
    /// </remarks>
    /// <response code="200">Страница проектов.</response>
    /// <response code="400">Некорректные параметры выборки.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    [HttpGet]
    [ProducesResponseType<PagedHttpResponse<ProjectHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List([FromQuery] ProjectPageQuery query, CancellationToken cancellationToken)
    {
        var result = await projectService.GetPageAsync(query.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.ToResponse())
            : result.Error.ToProblem(this);
    }

    /// <summary>Карточка проекта со счётчиками документов.</summary>
    /// <response code="200">Проект и счётчики.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}")]
    [ProducesResponseType<ProjectDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
    {
        var result = await projectService.GetDetailsAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(ProjectDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Счётчики документов проекта по статусам.</summary>
    /// <remarks>Отдельный путь нужен экрану документов: карточка проекта грузится не всегда.</remarks>
    /// <response code="200">Счётчики по статусам.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/documents/count")]
    [ProducesResponseType<ProjectDocumentsCountHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DocumentsCount(long id, CancellationToken cancellationToken)
    {
        var result = await projectService.GetDocumentsCountAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(ProjectDocumentsCountHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }
}
