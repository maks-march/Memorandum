using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Mapping;
using Memorandum.Application.Documents;
using Memorandum.Application.Documents.Models;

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
public sealed class ProjectDocumentsController(
    IDocumentService documentService,
    IDocumentImportService importService) : ControllerBase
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
    // [fix(audit-2026-12-26)] Явно ограничиваем действие создания документа HTTP-методом POST.
    [HttpPost]
    [RequireAntiforgeryToken]
    public async Task<IActionResult> Create(
        long projectId,
        [FromBody] CreateDocumentHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await documentService.CreateAsync(
            projectId,
            new Memorandum.Application.Documents.Models.CreateDocumentRequest(
                request.Title,
                request.SchemaCode,
                request.Kind),
            cancellationToken);

        return result.IsSuccess
            ? Created($"/api/v1/documents/{result.Value.Id}", DocumentHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Импорт пояснительной записки из XML.</summary>
    /// <remarks>
    /// <c>multipart/form-data</c>: <c>file</c> (≤ 10 МБ) и необязательный <c>title</c>,
    /// иначе заголовком становится имя файла. Версия схемы определяется по пространству
    /// имён корня, чужая редакция — 422 <c>IMPORT_UNKNOWN_VERSION</c>. Файл читается без
    /// DOCTYPE и внешних сущностей: XXE и «billion laughs» дают 422 <c>INVALID_XML</c>,
    /// файлы сервера не читаются. Переносятся значения по путям каталога полей,
    /// остальное возвращается в <c>warnings</c>.
    /// </remarks>
    /// <response code="201">Документ создан, содержимое перенесено.</response>
    /// <response code="400">Нет файла в форме.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет создавать документы.</response>
    /// <response code="404">Проекта нет или он принадлежит другой организации.</response>
    /// <response code="409">Документ с таким заголовком в проекте уже есть.</response>
    /// <response code="413">Файл больше 10 МБ.</response>
    /// <response code="422">XML не разбирается или версия схемы не распознана.</response>
    [HttpPost("import")]
    [RequireAntiforgeryToken]
    [RequestSizeLimit(DocumentImportService.MaxFileBytes + 1024 * 1024)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<DocumentImportResultHttpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Import(
        long projectId,
        [FromForm] DocumentImportForm form,
        [FromQuery] string? kind,
        CancellationToken cancellationToken)
    {
        if (form.File is null || form.File.Length == 0)
            return Problem(
                title: "Ошибка валидации",
                detail: "Файл импорта обязателен: поле формы «file».",
                statusCode: StatusCodes.Status400BadRequest);

        byte[] content;

        using (var stream = new MemoryStream())
        {
            await form.File.CopyToAsync(stream, cancellationToken);
            content = stream.ToArray();
        }

        // [fix(import-schema-title)] Передаём опциональный schemaCode из формы импорта, если пользователь выбрал схему явно.
        var result = await importService.ImportAsync(
            projectId,
            new ImportFile(Path.GetFileName(form.File.FileName), content),
            form.Title,
            form.Kind ?? kind,
            form.SchemaCode,
            cancellationToken);

        return result.IsSuccess
            ? Created($"/api/v1/documents/{result.Value.DocumentId}", DocumentImportResultHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }
}
