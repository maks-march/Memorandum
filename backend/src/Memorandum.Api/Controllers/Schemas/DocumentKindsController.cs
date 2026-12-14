using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Api.Mapping;
using Memorandum.Application.Schemas;

namespace Memorandum.Api.Controllers.Schemas;

/// <summary>Виды документа, для которых в сервисе есть активные версии схемы.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/document-kinds")]
[Tags("Schemas")]
[Authorize]
public sealed class DocumentKindsController(ISchemaVersionService schemaService) : ControllerBase
{
    /// <summary>Перечень видов: встроенные первыми, загруженные — по коду.</summary>
    /// <remarks>
    /// Вид документа — произвольный код, введённый администратором при загрузке схемы:
    /// перечень отдаёт только те виды, у которых есть активная версия, поэтому форма
    /// создания документа не предложит вид без шаблона.
    /// </remarks>
    /// <response code="200">Коды и названия видов.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DocumentKindHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var result = await schemaService.GetKindsAsync(cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DocumentKindHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }
}
