using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Mapping;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;
using Memorandum.Application.Documents;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Documents;

namespace Memorandum.Api.Controllers.Documents;

/// <summary>Вложения документа: файлы справок по разделам и полям формы.</summary>
/// <remarks>
/// Файлы лежат на томе и отдаются только через API: публичных ссылок у вложений нет.
/// Изоляция та же, что у документов: чужой документ неотличим от несуществующего (404).
/// Вложение не влияет на XML-выгрузку и на результат XSD-проверки.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/documents/{id:long}/attachments")]
[Tags("Documents")]
[Authorize]
public sealed class DocumentAttachmentsController(IDocumentAttachmentService service) : ControllerBase
{
    /// <summary>Загрузить файл.</summary>
    /// <remarks>
    /// <c>multipart/form-data</c>: <c>file</c>, <c>section</c>, <c>fieldId?</c>, <c>rowIndex?</c>.
    /// Пределы: 20 МБ на файл (<c>FILE_TOO_LARGE</c>), 10 файлов на документ
    /// (<c>ATTACHMENT_LIMIT</c>). Тип проверяется по расширению и типу содержимого
    /// (<c>FILE_TYPE_NOT_ALLOWED</c>), исполняемые расширения запрещены. Повторная загрузка
    /// того же файла возвращает прежнее вложение со статусом 200.
    /// </remarks>
    /// <response code="201">Вложение создано.</response>
    /// <response code="200">Такой файл уже приложен к документу.</response>
    /// <response code="400">Нет файла или неизвестный раздел.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">Предел числа вложений.</response>
    /// <response code="413">Файл больше 20 МБ.</response>
    /// <response code="415">Тип файла не поддерживается.</response>
    [HttpPost]
    [RequireAntiforgeryToken]
    [RequestSizeLimit(DocumentAttachment.MaxSizeBytes + 1024 * 1024)]
    [ProducesResponseType<DocumentAttachmentHttpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<DocumentAttachmentHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    public async Task<IActionResult> Upload(
        long id,
        [FromForm] DocumentAttachmentForm form,
        CancellationToken cancellationToken)
    {
        if (form.File is null || form.File.Length == 0)
            return Error.Business(ErrorCodes.Required, "Файл вложения обязателен.").ToProblem(this);

        byte[] content;

        using (var stream = new MemoryStream())
        {
            await form.File.CopyToAsync(stream, cancellationToken);
            content = stream.ToArray();
        }

        var result = await service.UploadAsync(
            id,
            new AttachmentUpload(
                Path.GetFileName(form.File.FileName),
                form.File.ContentType,
                form.Section,
                form.FieldId,
                form.RowIndex,
                content),
            cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        return result.Value.Existed
            ? Ok(DocumentAttachmentHttpResponse.From(result.Value))
            : StatusCode(StatusCodes.Status201Created, DocumentAttachmentHttpResponse.From(result.Value));
    }

    /// <summary>Вложения документа, свежие первыми.</summary>
    /// <remarks>
    /// Фильтры необязательны: <c>section</c> — код раздела, <c>fieldId</c> — поле формы.
    /// <c>ETag</c> считается по составу вложений: список меняется при загрузке и удалении.
    /// </remarks>
    /// <response code="200">Список вложений.</response>
    /// <response code="400">Неизвестный раздел.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DocumentAttachmentHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(
        long id,
        [FromQuery] string? section,
        [FromQuery] string? fieldId,
        CancellationToken cancellationToken)
    {
        var result = await service.GetListAsync(id, new DocumentAttachmentQuery(section, fieldId), cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        Response.Headers.ETag = $"\"{Version(result.Value)}\"";
        Response.Headers.CacheControl = "private, max-age=0";

        return Ok(result.Value.Select(DocumentAttachmentHttpResponse.From).ToArray());
    }

    /// <summary>Скачать файл вложения.</summary>
    /// <remarks>
    /// Отдаётся исходное имя файла и хеш в <c>ETag</c>: браузер не закэширует подменённый файл.
    /// </remarks>
    /// <response code="200">Файл вложения.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа или вложения нет.</response>
    /// <response code="503">Файл недоступен в хранилище.</response>
    [HttpGet("{attachmentId:long}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Download(long id, long attachmentId, CancellationToken cancellationToken)
    {
        var result = await service.GetFileAsync(id, attachmentId, cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        Response.Headers.ETag = $"\"{result.Value.Attachment.Sha256}\"";
        Response.Headers.CacheControl = "private, max-age=0";

        return File(result.Value.Content, result.Value.Attachment.ContentType, result.Value.Attachment.FileName);
    }

    /// <summary>Удалить вложение.</summary>
    /// <remarks>
    /// Удаление необратимо: запись и файл стираются. Повторный вызов — 404.
    /// </remarks>
    /// <response code="204">Вложение удалено.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа или вложения нет.</response>
    [HttpDelete("{attachmentId:long}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(long id, long attachmentId, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, attachmentId, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }

    /// <summary>Отпечаток списка вложений: хеши по порядку — по нему видно любое изменение.</summary>
    private static string Version(IReadOnlyList<DocumentAttachmentDto> items) =>
        Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(string.Join("|", items.Select(item => $"{item.Id}:{item.Sha256}")))))
            [..32];
}
