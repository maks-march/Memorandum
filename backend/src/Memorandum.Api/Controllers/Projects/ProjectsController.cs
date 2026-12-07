using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Api.Mapping;
using Memorandum.Application.Projects;
using Memorandum.Application.Projects.Models;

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
public sealed class ProjectsController(
    IProjectService projectService,
    IProjectCardService projectCardService) : ControllerBase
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

    /// <summary>Создать проект.</summary>
    /// <remarks>
    /// Создатель становится участником проекта. Ответственный необязателен, но если
    /// указан — это должен быть активный сотрудник организации: ответственным может
    /// быть только участник, иначе он не увидит документы проекта.
    /// </remarks>
    /// <response code="201">Проект создан.</response>
    /// <response code="400">Некорректные поля запроса.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет создавать проекты.</response>
    /// <response code="409">Проект с таким названием в организации уже есть.</response>
    [HttpPost]
    [RequireAntiforgeryToken]
    [ProducesResponseType<ProjectDetailsHttpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(
        [FromBody] CreateProjectHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await projectCardService.CreateAsync(request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Created($"/api/v1/projects/{result.Value.Project.Id}", ProjectDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Изменить карточку проекта.</summary>
    /// <remarks>
    /// Частичная правка: незаданные поля остаются прежними. Правка архивного
    /// проекта невозможна — сначала восстановление (409 <c>PROJECT_ARCHIVED</c>).
    /// </remarks>
    /// <response code="200">Проект после изменений.</response>
    /// <response code="400">Некорректные поля запроса.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять проекты.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    /// <response code="409">Архивный проект или занятое название.</response>
    [HttpPatch("{id:long}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<ProjectDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        long id,
        [FromBody] UpdateProjectHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await projectCardService.UpdateAsync(id, request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(ProjectDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>В архив.</summary>
    /// <remarks>Архивный проект доступен только для чтения; документы в нём остаются.</remarks>
    /// <response code="200">Проект после изменений.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять проекты.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/archive")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<ProjectDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Archive(long id, CancellationToken cancellationToken)
    {
        var result = await projectCardService.ArchiveAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(ProjectDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Из архива.</summary>
    /// <response code="200">Проект после изменений.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять проекты.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/unarchive")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<ProjectDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unarchive(long id, CancellationToken cancellationToken)
    {
        var result = await projectCardService.UnarchiveAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(ProjectDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }
}
