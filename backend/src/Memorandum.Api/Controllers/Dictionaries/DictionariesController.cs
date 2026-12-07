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
public sealed class DictionariesController(IDictionaryService dictionaryService) : ControllerBase
{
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
