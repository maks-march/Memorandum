using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Mapping;
using Memorandum.Application.Documents;

namespace Memorandum.Api.Controllers.Documents;

/// <summary>Документы конкретного проекта: список и создание.</summary>
/// <remarks>
/// Список — тот же контракт, что у <c>/api/v1/documents</c>; фильтр по проекту
/// в пути. Создание — единственный путь завести пояснительную записку.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/projects/{projectId:long}/documents")]
[Tags("Documents")]
[Authorize]
public sealed class ProjectDocumentsController(IDocumentService documentService) : ControllerBase
{
    /// <summary>Документы проекта.</summary>
    /// <response code="200">Страница документов проекта.</response>
    /// <response code="400">Некорректные параметры выборки.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    [HttpGet]
    [ProducesResponseType<PagedHttpResponse<DocumentHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(
        long projectId,
        [FromQuery] DocumentPageQuery query,
        CancellationToken cancellationToken)
    {
        var result = await documentService.GetPageAsync(
            query.ToRequest(projectId),
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.ToResponse())
            : result.Error.ToProblem(this);
    }

    /// <summary>Создать пояснительную записку.</summary>
    /// <remarks>
    /// Документ создаётся в статусе <c>draft</c>; версия схемы фиксируется здесь
    /// и в дальнейшем не меняется — смена схемы означает новый документ.
    /// </remarks>
    /// <response code="201">Документ создан.</response>
    /// <response code="400">Некорректные поля запроса.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет создавать документы.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    /// <response code="409">Документ с таким заголовком в проекте уже есть.</response>
    [RequireAntiforgeryToken]
    public async Task<IActionResult> Create(
        long projectId,
        [FromBody] CreateDocumentHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await documentService.CreateAsync(
            projectId,
            new Memorandum.Application.Documents.Models.CreateDocumentRequest(request.Title, request.SchemaCode),
            cancellationToken);

        return result.IsSuccess
            ? Created($"/api/v1/documents/{result.Value.Id}", DocumentHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }
}
