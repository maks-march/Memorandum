using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Schemas;

namespace Memorandum.Api.Controllers.Mocks;

/// <summary>Заглушки версий схем.</summary>
/// <remarks>
/// Только чтение и только Development: в проде контроллеров моков нет.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/mocks/schema-versions")]
[Tags("Mocks")]
[AllowAnonymous]
public sealed class SchemasMockController : ControllerBase
{
    /// <summary>Три версии, действующая — 01.07.</summary>
    /// <response code="200">Список версий схем.</response>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<SchemaVersionHttpResponse>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<SchemaVersionHttpResponse>> List() =>
        Ok(new[]
        {
            new SchemaVersionHttpResponse("01.07", "Редакция 01.07", new DateTime(2026, 6, 11, 0, 0, 0, DateTimeKind.Utc), IsDefault: true),
            new SchemaVersionHttpResponse("01.06", "Редакция 01.06", new DateTime(2026, 1, 29, 0, 0, 0, DateTimeKind.Utc), IsDefault: false),
            new SchemaVersionHttpResponse("01.05", "Редакция 01.05", new DateTime(2025, 3, 28, 0, 0, 0, DateTimeKind.Utc), IsDefault: false),
        });

    /// <summary>Manifest полей версии.</summary>
    /// <response code="200">Поля раздела с признаком обязательности.</response>
    [HttpGet("{code}/fields")]
    [ProducesResponseType<IReadOnlyList<SchemaFieldHttpResponse>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<SchemaFieldHttpResponse>> Fields(string code) =>
        Ok(new[]
        {
            new SchemaFieldHttpResponse("objectName", "object", "Наименование объекта", "String", true, null, "/object/name"),
            new SchemaFieldHttpResponse("oktmoCode", "object", "Код ОКТМО", "Reference", true, "oktmo", "/object/oktmo"),
        });
}
