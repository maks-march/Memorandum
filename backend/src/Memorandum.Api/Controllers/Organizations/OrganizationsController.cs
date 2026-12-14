using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Organizations;
using Memorandum.Api.Mapping;
using Memorandum.Application.Organizations;

namespace Memorandum.Api.Controllers.Organizations;

/// <summary>Организация вошедшего пользователя и её сотрудники.</summary>
/// <remarks>
/// Идентификатор организации в запросе не принимается: организация берётся из участия
/// пользователя, поэтому чужие реквизиты недоступны ни при каком наборе параметров.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/organizations/current")]
[Tags("Organizations")]
[Authorize]
public sealed class OrganizationsController(IOrganizationService organizationService) : ControllerBase
{
    /// <summary>Реквизиты организации.</summary>
    /// <response code="200">Организация.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    [HttpGet]
    [ProducesResponseType<OrganizationDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await organizationService.GetAsync(cancellationToken);

        return result.IsSuccess
            ? Ok(OrganizationDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Изменить реквизиты.</summary>
    /// <remarks>
    /// Частичная правка. ИНН, КПП и ОГРН — только цифры установленной длины
    /// (400 <c>INVALID_FORMAT</c>); у иностранной организации они очищаются.
    /// </remarks>
    /// <response code="200">Организация после изменений.</response>
    /// <response code="400">Некорректные реквизиты.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Менять реквизиты может только администратор организации.</response>
    [HttpPatch]
    [RequireAntiforgeryToken]
    [ProducesResponseType<OrganizationDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Update(
        [FromBody] UpdateOrganizationHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await organizationService.UpdateAsync(request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(OrganizationDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Сотрудники организации.</summary>
    /// <remarks>Список нужен экрану выбора ответственного за проект и документ.</remarks>
    /// <response code="200">Активные участия с ролью и должностью.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    [HttpGet("members")]
    [ProducesResponseType<IReadOnlyList<OrganizationMemberHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Members(CancellationToken cancellationToken)
    {
        var result = await organizationService.GetMembersAsync(cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(OrganizationMemberHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Изменить роль или должность сотрудника.</summary>
    /// <remarks>
    /// Последнего администратора понизить нельзя (409 <c>LAST_ORG_ADMIN_REQUIRED</c>).
    /// Должность попадает в пояснительную записку, поэтому меняется здесь, а не в профиле.
    /// </remarks>
    /// <response code="200">Сотрудник после изменений.</response>
    /// <response code="400">Неизвестная роль.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Менять роли может только администратор организации.</response>
    /// <response code="404">Сотрудник не состоит в организации.</response>
    /// <response code="409">Это последний администратор организации.</response>
    [HttpPatch("members/{userId:long}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<OrganizationMemberHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateMember(
        long userId,
        [FromBody] UpdateMemberHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await organizationService.UpdateMemberAsync(userId, request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(OrganizationMemberHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Исключить сотрудника из организации.</summary>
    /// <remarks>
    /// Участие становится неактивным, учётная запись сохраняется: сотрудник может
    /// вернуться в организацию по новому приглашению. Последнего администратора
    /// исключить нельзя — 409.
    /// </remarks>
    /// <response code="204">Сотрудник исключён.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Исключать может только администратор организации.</response>
    /// <response code="404">Сотрудник не состоит в организации.</response>
    /// <response code="409">Это последний администратор организации.</response>
    [HttpDelete("members/{userId:long}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveMember(long userId, CancellationToken cancellationToken)
    {
        var result = await organizationService.RemoveMemberAsync(userId, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }
}
