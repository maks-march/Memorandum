using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Api.Mapping;
using Memorandum.Application.Schemas;

namespace Memorandum.Api.Controllers.Admin;

/// <summary>Публикация версий схем: комплект XSD и каталог полей.</summary>
/// <remarks>
/// Доступ — сервисный администратор: версия схемы общая для всех организаций.
/// Комплект публикуется только целиком: архив распаковывается, набор схем
/// компилируется, каталог берётся из <c>manifest.json</c>.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/schema-versions")]
[Tags("Admin.SchemaVersions")]
[Authorize]
public sealed class AdminSchemaVersionsController(ISchemaPackageService packageService) : ControllerBase
{
    /// <summary>Загрузить комплект схемы и скомпилировать его.</summary>
    /// <remarks>
    /// Форма: <c>zip</c> (архив с XSD, XSL и <c>manifest.json</c>) и метаданные
    /// <c>code</c>, <c>title</c>, <c>effectiveFrom</c>, <c>isActive</c>, <c>isDefault</c>.
    /// Корневой XSD — файл, на который не ссылаются другие XSD; набор компилируется
    /// без обращения к сети. Код неопубликованной версии перезаписывает её комплект,
    /// опубликованную версию заменить нельзя (409).
    /// </remarks>
    /// <response code="201">Версия создана и скомпилирована.</response>
    /// <response code="200">Комплект существующей неопубликованной версии заменён.</response>
    /// <response code="400">Нет архива или некорректные метаданные.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="409">Версия опубликована.</response>
    /// <response code="422">Архив не читается, схема не компилируется или каталог полей некорректен.</response>
    [HttpPost]
    [RequireAntiforgeryToken]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<SchemaVersionDetailsHttpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<SchemaVersionDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Upload(
        [FromForm] SchemaPackageUploadForm form,
        CancellationToken cancellationToken)
    {
        if (form.Zip is null)
            return Problem(
                title: "Ошибка валидации",
                detail: "Архив комплекта обязателен: поле формы «zip».",
                statusCode: StatusCodes.Status400BadRequest);

        // Архив читается до сценария: Application не знает про ASP.NET.
        var package = await ReadPackageAsync(form.Zip, cancellationToken);

        if (package.IsFailure)
            return package.Error.ToProblem(this);

        var request = new UploadSchemaVersionRequest(
            form.Code,
            form.Title,
            form.EffectiveFrom,
            form.IsActive,
            form.IsDefault);

        var result = await packageService.UploadAsync(request, package.Value, cancellationToken);

        return result.IsSuccess
            ? StatusCode(result.Value.Existing ? StatusCodes.Status200OK : StatusCodes.Status201Created, SchemaVersionDetailsHttpResponse.From(result.Value.Version))
            : result.Error.ToProblem(this);
    }

    /// <summary>Архив из формы: только zip и в пределах допустимого размера.</summary>
    private async Task<Application.Common.Result<SchemaPackageFile>> ReadPackageAsync(
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(Path.GetExtension(file.FileName), ".zip", StringComparison.OrdinalIgnoreCase))
            return Application.Common.Result<SchemaPackageFile>.Failure(
                Application.Common.Error.Business(
                    Domain.Common.ErrorCodes.SchemaCompileFailed,
                    "Комплект загружается zip-архивом: расширение файла — .zip."));

        if (file.Length == 0 || file.Length > SchemaPackage.MaxArchiveBytes)
            return Application.Common.Result<SchemaPackageFile>.Failure(
                Application.Common.Error.Business(
                    Domain.Common.ErrorCodes.SchemaCompileFailed,
                    $"Архив пуст или больше {SchemaPackage.MaxArchiveMb} МБ."));

        using var content = new MemoryStream();
        await file.CopyToAsync(content, cancellationToken);

        return Application.Common.Result<SchemaPackageFile>.Success(
            new SchemaPackageFile(file.FileName, content.ToArray()));
    }
}
