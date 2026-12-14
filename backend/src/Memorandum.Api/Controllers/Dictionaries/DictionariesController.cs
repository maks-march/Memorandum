using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Dictionaries;
using Memorandum.Api.Mapping;
using Memorandum.Application.Dictionaries;
using Memorandum.Domain.Dictionaries;

namespace Memorandum.Api.Controllers.Dictionaries;

/// <summary>Справочники формы: регионы, ОКТМО, единицы измерения, каталог ТЭП.</summary>
/// <remarks>
/// Только чтение и только активные элементы. Фильтр <c>q</c> ищет по коду и наименованию
/// без учёта регистра. Пустой справочник — не ошибка: экран покажет пустой список,
/// пока файл справочника не загружен.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/dictionaries")]
[Tags("Dictionaries")]
[Authorize]
public sealed class DictionariesController(
    IDictionaryService dictionaryService,
    IDictionaryCatalogService catalogService) : ControllerBase
{
    /// <summary>Каталог словарей формы: код, подпись, источник и количество значений.</summary>
    /// <remarks>
    /// Источник виден клиенту: <c>xsd</c> — значения пришли из версии схемы и меняются
    /// вместе с комплектом, <c>domain</c> и <c>service</c> — общие для всех редакций.
    /// </remarks>
    /// <response code="200">Словари сервиса, домена и схемы.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DictionaryCatalogItemHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Catalog(CancellationToken cancellationToken)
    {
        var result = await catalogService.GetCatalogAsync(cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DictionaryCatalogItemHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Значения словаря по коду: схема применима к словарям XSD.</summary>
    /// <remarks>
    /// Значения <c>xsd</c>-словарей привязаны к версии схемы: у 01.06 и 01.07 они
    /// отличаются, поэтому версию можно назвать в <c>schemaCode</c>. Ответ кешируется
    /// по <c>ETag</c> — хешу состава значений: перезагрузка комплекта меняет хеш.
    /// </remarks>
    /// <response code="200">Значения словаря.</response>
    /// <response code="304">Словарь не менялся: клиент использует свою копию.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Словаря нет.</response>
    [HttpGet("{code}")]
    [ProducesResponseType<IReadOnlyList<DictionaryValueHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Values(
        string code,
        [FromQuery] string? schemaCode,
        CancellationToken cancellationToken)
    {
        var result = await catalogService.GetValuesAsync(code, schemaCode, cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        var (items, etag) = result.Value;

        // Кеш общий для всех словарей: повторный запрос возвращает 304 без тела.
        if (etag is { Length: > 0 })
        {
            Response.Headers.ETag = $"\"{etag}\"";
            Response.Headers.CacheControl = "private, max-age=0, must-revalidate";

            if (Request.Headers.IfNoneMatch.Any(value =>
                    value is not null && value.Contains(etag, StringComparison.Ordinal)))
                return StatusCode(StatusCodes.Status304NotModified);
        }

        return Ok(items.Select(DictionaryValueHttpResponse.From).ToArray());
    }

    /// <summary>Субъекты РФ: код региона и наименование.</summary>
    /// <response code="200">Элементы справочника.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    [HttpGet("regions")]
    [ProducesResponseType<IReadOnlyList<DictionaryItemHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> Regions(string? q, CancellationToken cancellationToken) =>
        ListAsync(DictionaryKind.Region, q, parentCode: null, cancellationToken);

    /// <summary>ОКТМО: код и наименование муниципального образования.</summary>
    /// <response code="200">Элементы справочника.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    [HttpGet("oktmo")]
    [ProducesResponseType<IReadOnlyList<DictionaryItemHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> Oktmo(string? q, string? region, CancellationToken cancellationToken) =>
        ListAsync(DictionaryKind.Oktmo, q, region, cancellationToken);

    /// <summary>Единицы измерения для таблицы ТЭП.</summary>
    /// <response code="200">Элементы справочника.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    [HttpGet("units")]
    [ProducesResponseType<IReadOnlyList<DictionaryItemHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> Units(string? q, CancellationToken cancellationToken) =>
        ListAsync(DictionaryKind.Unit, q, parentCode: null, cancellationToken);

    /// <summary>Каталог показателей ТЭП (фильтр по типу объекта).</summary>
    /// <response code="200">Элементы справочника.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    [HttpGet("tep-catalog")]
    [ProducesResponseType<IReadOnlyList<DictionaryItemHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> TepCatalog(string? q, string? objectKind, CancellationToken cancellationToken) =>
        ListAsync(DictionaryKind.TepCatalog, q, objectKind, cancellationToken);

    private async Task<IActionResult> ListAsync(
        DictionaryKind kind,
        string? query,
        string? parentCode,
        CancellationToken cancellationToken)
    {
        var result = await dictionaryService.GetAsync(kind, query, parentCode, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DictionaryItemHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }
}
