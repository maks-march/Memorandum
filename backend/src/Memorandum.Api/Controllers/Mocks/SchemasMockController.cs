using Memorandum.Domain.Documents;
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
            Preview("01.07", "Редакция 01.07", new DateTime(2026, 6, 11, 0, 0, 0, DateTimeKind.Utc), isDefault: true),
            Preview("01.06", "Редакция 01.06", new DateTime(2026, 1, 29, 0, 0, 0, DateTimeKind.Utc), isDefault: false),
            Preview("01.05", "Редакция 01.05", new DateTime(2025, 3, 28, 0, 0, 0, DateTimeKind.Utc), isDefault: false),
        });

    /// <summary>Версия-заглушка: до разделения видов есть только пояснительная записка.</summary>
    private static SchemaVersionHttpResponse Preview(string code, string title, DateTime from, bool isDefault) =>
        new(
            code,
            title,
            from,
            isDefault,
            DocumentKinds.Default,
            DocumentKinds.ToTitle(DocumentKinds.Default) ?? DocumentKinds.Default,
            EffectiveTo: null);

    /// <summary>Manifest полей версии.</summary>
    /// <response code="200">Поля раздела с признаком обязательности.</response>
    [HttpGet("{code}/fields")]
    [ProducesResponseType<IReadOnlyList<SchemaFieldHttpResponse>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<SchemaFieldHttpResponse>> Fields(string code) =>
        Ok(FormManifestHttpResponse.Mock(code).Fields);

    /// <summary>Манифест формы: поля с оформлением и версией комплекта.</summary>
    /// <response code="200">Каталог полей версии.</response>
    [HttpGet("{code}/form-manifest")]
    [ProducesResponseType<FormManifestHttpResponse>(StatusCodes.Status200OK)]
    public ActionResult<FormManifestHttpResponse> FormManifest(string code) =>
        Ok(FormManifestHttpResponse.Mock(code));
}
