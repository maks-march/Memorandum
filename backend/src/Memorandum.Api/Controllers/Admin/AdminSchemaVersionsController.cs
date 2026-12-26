using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Api.Mapping;
using Memorandum.Application.Schemas;

namespace Memorandum.Api.Controllers.Admin;

/// <summary>Публикация версий схем: файл XSD и каталог полей.</summary>
/// <remarks>
/// Доступ — сервисный администратор: версия схемы общая для всех организаций.
/// Источник шаблона формы — только схема: файл компилируется, а каталог полей
/// собирается по объявлениям XSD, поэтому архив и манифест не принимаются.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/schema-versions")]
[Tags("Admin.SchemaVersions")]
[Authorize]
public sealed class AdminSchemaVersionsController(
    ISchemaPackageService packageService,
    ISchemaVersionService versionService,
    ISchemaAdminService adminService) : ControllerBase
{
    /// <summary>Загрузить схему документа и скомпилировать её.</summary>
    /// <remarks>
    /// Форма: <c>xsd</c> (файл схемы) и метаданные <c>code</c>, <c>title</c>, <c>kind</c>,
    /// <c>kindTitle</c>, <c>rootSection</c>, <c>effectiveFrom</c>, <c>isActive</c>,
    /// <c>isDefault</c>. Схема компилируется без обращения к сети, каталог полей
    /// собирается из её структуры. Код неопубликованной версии перезаписывает файл,
    /// опубликованную версию заменить нельзя (409).
    /// </remarks>
    /// <response code="201">Версия создана и скомпилирована.</response>
    /// <response code="200">Файл существующей неопубликованной версии заменён.</response>
    /// <response code="400">Нет файла схемы или некорректные метаданные.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="409">Версия опубликована.</response>
    /// <response code="422">Файл не читается, схема не компилируется или каталог содержит недопустимые данные.</response>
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
        // Архив больше не источник шаблона: подсказываем, что загружать файлом XSD.
        if (form.Xsd is null && form.Zip is not null)
            return Problem(
                title: "Ошибка валидации",
                detail: "Архив не принимается: загрузите схему файлом XSD в поле «xsd».",
                statusCode: StatusCodes.Status400BadRequest);

        if (form.Xsd is null)
            return Problem(
                title: "Ошибка валидации",
                detail: "Схема документа обязательна: поле формы «xsd».",
                statusCode: StatusCodes.Status400BadRequest);

        // Файл читается до сценария: Application не знает про ASP.NET.
        var package = await ReadSchemaAsync(form.Xsd, cancellationToken);

        if (package.IsFailure)
            return package.Error.ToProblem(this);

        var request = new UploadSchemaVersionRequest(
            form.Code,
            form.Title,
            form.EffectiveFrom,
            form.IsActive,
            form.IsDefault,
            form.RegistryCode,
            form.EffectiveTo,
            form.IsPublic,
            form.Kind,
            form.KindTitle,
            form.RootSection);

        var result = await packageService.UploadAsync(request, package.Value, cancellationToken);

        return result.IsSuccess
            ? StatusCode(result.Value.Existing ? StatusCodes.Status200OK : StatusCodes.Status201Created, SchemaVersionDetailsHttpResponse.From(result.Value.Version))
            : result.Error.ToProblem(this);
    }

    /// <summary>Правка сведений версии: код реестра, срок действия, публичность.</summary>
    /// <remarks>
    /// Комплект и каталог полей так не меняются: они приходят только архивом.
    /// Незаданное поле остаётся прежним; окончание действия раньше начала — 400.
    /// </remarks>
    /// <response code="200">Версия после изменений.</response>
    /// <response code="400">Некорректные значения: срок действия раньше начала.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="404">Версии схемы нет.</response>
    [HttpPatch("{code}")]
    [RequireAntiforgeryToken]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<SchemaVersionDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        string code,
        [FromForm] SchemaVersionEditForm form,
        CancellationToken cancellationToken)
    {
        var result = await versionService.UpdateAsync(
            code,
            new UpdateSchemaVersionRequest(form.RegistryCode, form.EffectiveTo, form.IsPublic),
            form.Kind,
            cancellationToken);

        return result.IsSuccess
            ? Ok(SchemaVersionDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Явно назначить активную версию схемы версией по умолчанию для её вида.</summary>
    [HttpPost("{code}/default")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<SchemaVersionDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetDefault(
        string code, [FromQuery] string kind, CancellationToken cancellationToken)
    {
        var result = await versionService.SetDefaultAsync(code, kind, cancellationToken);
        return result.IsSuccess
            ? Ok(SchemaVersionDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Пересборка комплекта: набор схем и каталог полей собираются заново.</summary>
    /// <remarks>
    /// Нужна, когда комплект уже в базе, а набор не собрался или сервис обновлён.
    /// Неудача возвращает 422 <c>SCHEMA_COMPILE_FAILED</c> с текстом компиляции;
    /// опубликованная версия при этом остаётся рабочей.
    /// </remarks>
    /// <response code="200">Комплект собран.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="404">Версии схемы нет.</response>
    /// <response code="422">Набор схем не компилируется.</response>
    [HttpPost("{code}/compile")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<SchemaCompileHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Compile(
        string code,
        [FromQuery] string? kind,
        CancellationToken cancellationToken)
    {
        var result = await adminService.CompileAsync(code, kind, cancellationToken);

        return result.IsSuccess
            ? Ok(SchemaCompileHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Каталог комплекта: типы, ключи, словари и элементы.</summary>
    /// <remarks>
    /// Ответ собирается по скомпилированному набору: второй раз архив не распаковывается.
    /// Словари показывают, сколько значений пришло в версию из <c>xs:enumeration</c>.
    /// </remarks>
    /// <response code="200">Состав комплекта.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="404">Версии схемы нет.</response>
    /// <response code="422">Комплект не собран или не компилируется.</response>
    [HttpGet("{code}/catalog")]
    [ProducesResponseType<SchemaCatalogHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Catalog(
        string code,
        [FromQuery] string? kind,
        CancellationToken cancellationToken)
    {
        var result = await adminService.GetCatalogAsync(code, kind, cancellationToken);

        return result.IsSuccess
            ? Ok(SchemaCatalogHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Файл схемы ровно в том виде, в каком его загрузили.</summary>
    /// <remarks>
    /// Хеш файла отдаётся в <c>ETag</c>: по нему видно, что файл не подменён.
    /// Путь берётся из ответа загрузки версии; неизвестный путь — 404.
    /// </remarks>
    /// <response code="200">Содержимое файла.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="404">Версии или файла в комплекте нет.</response>
    [HttpGet("{code}/files/{*path}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> File(
        string code,
        string path,
        [FromQuery] string? kind,
        CancellationToken cancellationToken)
    {
        var result = await adminService.GetFileAsync(code, path, kind, cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        Response.Headers.ETag = $"\"{result.Value.Sha256}\"";
        Response.Headers.CacheControl = "private, max-age=0";

        return File(result.Value.Content, result.Value.ContentType, Path.GetFileName(result.Value.Path));
    }

    /// <summary>Что изменилось в каталоге полей между версиями.</summary>
    /// <remarks>
    /// Сравниваются манифесты двух версий: появившиеся, исчезнувшие и изменённые поля
    /// с описанием «было / стало». Так видно, что сломает уже заполненные документы.
    /// </remarks>
    /// <response code="200">Список изменений по полям.</response>
    /// <response code="400">Не указана версия для сравнения.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не администратор сервиса.</response>
    /// <response code="404">Одной из версий нет.</response>
    /// <response code="409">Код есть у нескольких видов; сравнение разных видов не делается.</response>
    [HttpGet("{code}/manifest/diff")]
    [ProducesResponseType<IReadOnlyList<SchemaManifestDiffHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ManifestDiff(
        string code,
        [FromQuery] string? from,
        [FromQuery] string? kind,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(from))
            return Problem(
                title: "Ошибка валидации",
                detail: "Укажите версию для сравнения: параметр «from».",
                statusCode: StatusCodes.Status400BadRequest);

        var result = await adminService.GetManifestDiffAsync(code, from, kind, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(SchemaManifestDiffHttpResponse.Of).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Схема из формы: только <c>.xsd</c> и в пределах допустимого размера.</summary>
    private async Task<Application.Common.Result<SchemaPackageFile>> ReadSchemaAsync(
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(Path.GetExtension(file.FileName), ".xsd", StringComparison.OrdinalIgnoreCase))
            return Application.Common.Result<SchemaPackageFile>.Failure(
                Application.Common.Error.Business(
                    Domain.Common.ErrorCodes.SchemaCompileFailed,
                    "Схема загружается файлом XSD: расширение файла — .xsd."));

        // [fix(audit-2026-12-26-v2)] Превышение размера XSD (>16 МБ) отдаёт 413 FILE_TOO_LARGE по контракту docs/api.md §10.3.
        if (file.Length > SchemaPackage.MaxFileBytes)
            return Application.Common.Result<SchemaPackageFile>.Failure(
                Application.Common.Error.Business(
                    Domain.Common.ErrorCodes.FileTooLarge,
                    $"Файл схемы больше {SchemaPackage.MaxFileBytes / (1024 * 1024)} МБ."));

        if (file.Length == 0)
            return Application.Common.Result<SchemaPackageFile>.Failure(
                Application.Common.Error.Business(
                    Domain.Common.ErrorCodes.SchemaCompileFailed,
                    "Файл схемы пуст."));

        using var content = new MemoryStream();
        await file.CopyToAsync(content, cancellationToken);

        return Application.Common.Result<SchemaPackageFile>.Success(
            new SchemaPackageFile(file.FileName, content.ToArray()));
    }
}
