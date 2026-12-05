using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Mapping;
using Memorandum.Application.Documents;

namespace Memorandum.Api.Controllers.Documents;

/// <summary>Пояснительные записки организации пользователя.</summary>
/// <remarks>
/// Организация берётся из участия пользователя: чужие документы недоступны
/// ни при каком наборе фильтров, включая <c>projectId</c>.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/documents")]
[Tags("Documents")]
[Authorize]
public sealed class DocumentsController(IDocumentService documentService) : ControllerBase
{
    /// <summary>Список документов с фильтрами таблицы «Все документы».</summary>
    /// <remarks>
    /// Поиск идёт по заголовку документа. Сортировка: <c>-updatedAt</c> (по умолчанию),
    /// <c>updatedAt</c>, <c>title</c>, <c>-title</c>, <c>status</c>.
    /// </remarks>
    /// <response code="200">Страница документов.</response>
    /// <response code="400">Некорректные параметры выборки.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    /// <response code="404">Проект из фильтра не найден в своей организации.</response>
    [HttpGet]
    [ProducesResponseType<PagedHttpResponse<DocumentHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List([FromQuery] DocumentPageQuery query, CancellationToken cancellationToken)
    {
        var result = await documentService.GetPageAsync(query.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.ToResponse())
            : result.Error.ToProblem(this);
    }

    /// <summary>Карточка документа.</summary>
    /// <response code="200">Документ.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}")]
    [ProducesResponseType<DocumentHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken)
    {
        var result = await documentService.GetAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Документ в архив: статус запоминается для восстановления.</summary>
    /// <response code="204">Документ в архиве.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/archive")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Archive(long id, CancellationToken cancellationToken)
    {
        var result = await documentService.ArchiveAsync(id, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }

    /// <summary>Документ из архива: возвращается статус, который был до архивации.</summary>
    /// <response code="204">Документ восстановлен.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/unarchive")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unarchive(long id, CancellationToken cancellationToken)
    {
        var result = await documentService.UnarchiveAsync(id, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }
}
