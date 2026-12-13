using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Api.Mapping;
using Memorandum.Application.Schemas;

namespace Memorandum.Api.Controllers.Schemas;

/// <summary>Версии XML-схем, доступные для новых документов.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/schema-versions")]
[Tags("Schemas")]
[Authorize]
public sealed class SchemaVersionsController(
    ISchemaVersionService schemaService,
    ISchemaAdminService adminService) : ControllerBase
{
    /// <summary>Активные версии схем: свежая и версия по умолчанию — первыми.</summary>
    /// <remarks>
    /// Ответ — массив, а не страница: версий единицы, и они целиком нужны
    /// форме создания документа.
    /// </remarks>
    /// <response code="200">Список версий.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<SchemaVersionHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var result = await schemaService.GetActiveAsync(cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(SchemaVersionHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Каталог полей версии схемы.</summary>
    /// <remarks>
    /// Из этого каталога редактор строит разделы формы и считает прогресс заполнения.
    /// Порядок — по коду раздела и порядку поля в схеме.
    /// </remarks>
    /// <response code="200">Поля версии; пустой массив, если комплект ещё не разобран.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Версии схемы нет.</response>
    [HttpGet("{code}/fields")]
    [ProducesResponseType<IReadOnlyList<SchemaFieldHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Fields(string code, CancellationToken cancellationToken)
    {
        var result = await schemaService.GetFieldsAsync(code, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(SchemaFieldHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Манифест версии в формате загрузки: каталог полей для миграции и аудита.</summary>
    /// <remarks>
    /// Тот же манифест, что приходит в архиве комплекта, — им можно описать новую
    /// редакцию и сверить, что перенеслось. Доступен всем ролям организации:
    /// секретов в подписях полей нет, а разработке он нужен без админских прав.
    /// </remarks>
    /// <response code="200">Манифест: код версии, номер правки и поля каталога.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Версии схемы нет.</response>
    [HttpGet("{code}/manifest")]
    [ProducesResponseType<SchemaManifestHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Manifest(string code, CancellationToken cancellationToken)
    {
        var result = await adminService.GetManifestAsync(code, cancellationToken);

        return result.IsSuccess
            ? Ok(SchemaManifestHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Манифест формы по версии схемы: каталог полей для редактора.</summary>
    /// <remarks>
    /// Ответ кешируется по <c>ETag</c> — хешу комплекта схемы: комплект неизменяем,
    /// поэтому повторный запрос возвращает <c>304</c> без тела. Форма строится
    /// из манифеста: <c>kind</c> даёт виджет, <c>required</c> — обязательность,
    /// <c>format</c>, <c>hint</c>, <c>group</c> и <c>dictionary</c> — оформление поля.
    /// </remarks>
    /// <response code="200">Манифест полей и версия комплекта.</response>
    /// <response code="304">Манифест не менялся: клиент использует свою копию.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Версии схемы нет.</response>
    [HttpGet("{code}/form-manifest")]
    [ProducesResponseType<FormManifestHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> FormManifest(string code, CancellationToken cancellationToken)
    {
        var result = await schemaService.GetFormManifestAsync(code, cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        var manifest = FormManifestHttpResponse.From(result.Value);
        var etag = manifest.ManifestSha256 ?? manifest.Version;

        // ETag — хеш манифеста: он меняется только вместе с каталогом полей,
        // поэтому форма живёт в кеше клиента всё время жизни версии схемы.
        if (etag is { Length: > 0 })
        {
            Response.Headers.ETag = $"\"{etag}\"";
            Response.Headers.CacheControl = "private, max-age=0, must-revalidate";

            if (Request.Headers.IfNoneMatch.Any(value =>
                    value is not null && value.Contains(etag, StringComparison.Ordinal)))
                return StatusCode(StatusCodes.Status304NotModified);
        }

        return Ok(manifest);
    }
}
