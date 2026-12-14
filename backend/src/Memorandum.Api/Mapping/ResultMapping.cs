using Microsoft.AspNetCore.Mvc;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;

namespace Memorandum.Api.Mapping;

/// <summary>
/// Единственное место, где код ошибки Application превращается в HTTP-статус.
/// Тело — ProblemDetails (application/problem+json), коды стабильны для фронта.
/// </summary>
internal static class ResultMapping
{
    public static IActionResult ToProblem(this Error error, ControllerBase controller)
    {
        var traceId = controller.HttpContext.TraceIdentifier;

        if (error.FieldErrors is { Count: > 0 })
        {
            var validation = new HttpValidationProblemDetails(
                new Dictionary<string, string[]>(error.FieldErrors))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Ошибка валидации",
                Detail = error.Message,
            };
            validation.Extensions["traceId"] = traceId;

            return new BadRequestObjectResult(validation);
        }

        var status = StatusFor(error.Code);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = TitleFor(status),
            Detail = error.Message,
            Instance = controller.HttpContext.Request.Path,
        };
        problem.Extensions["code"] = error.Code;
        problem.Extensions["traceId"] = traceId;

        if (error.Details is { Count: > 0 })
            problem.Extensions["details"] = error.Details;

        return new ObjectResult(problem) { StatusCode = status };
    }

    private static int StatusFor(string code) => code switch
    {
        ErrorCodes.NotFound => StatusCodes.Status404NotFound,
        ErrorCodes.TooManyRequests or ErrorCodes.ResetTooManyRequests => StatusCodes.Status429TooManyRequests,
        // Внешнее хранилище (Redis) не отвечает: это не ошибка клиента, запрос можно повторить.
        ErrorCodes.StorageUnavailable => StatusCodes.Status503ServiceUnavailable,
        ErrorCodes.Forbidden => StatusCodes.Status403Forbidden,
        // Вложение: размер и тип файла проверяются до сохранения, ответы — по HTTP-смыслу.
        ErrorCodes.FileTooLarge => StatusCodes.Status413PayloadTooLarge,
        ErrorCodes.FileTypeNotAllowed => StatusCodes.Status415UnsupportedMediaType,
        // Код приглашения не подошёл: запрос понятен, но состояние кода не то.
        ErrorCodes.InviteCodeInvalid or ErrorCodes.InviteCodeExpired
            or ErrorCodes.InviteCodeMissing => StatusCodes.Status422UnprocessableEntity,
        ErrorCodes.InvalidCredentials or ErrorCodes.UserInactive => StatusCodes.Status401Unauthorized,
        // Состояние не то, чтобы выполнить операцию: объект в архиве, заголовок занят,
        // версия схемы уже используется. Клиент может исправить запрос и повторить.
        ErrorCodes.EmailDuplicate or ErrorCodes.ReferenceInUse
            or ErrorCodes.MemberAlreadyExists or ErrorCodes.OrganizationInactive
            or ErrorCodes.LastOrgAdminRequired or ErrorCodes.ProjectArchived
            or ErrorCodes.ProjectHasDocuments or ErrorCodes.DocumentArchived
            or ErrorCodes.DocumentNotEditable or ErrorCodes.DocumentTitleDuplicate
            or ErrorCodes.DocumentNotVerified or ErrorCodes.SchemaInUse
            or ErrorCodes.SchemaImmutable or ErrorCodes.SchemaAmbiguous
            or ErrorCodes.ParticipantDuplicateGip or ErrorCodes.StaleVersion
            or ErrorCodes.AttachmentLimit
            => StatusCodes.Status409Conflict,
        // Ссылка на справочник не разрешилась: версия схемы не найдена или не подходит.
        ErrorCodes.SchemaNotFound or ErrorCodes.SchemaInactive or ErrorCodes.SchemaMismatch
            or ErrorCodes.SchemaVersionInactive or ErrorCodes.ImportUnknownVersion
            // Комплект схемы не читается или не компилируется: запрос понятен, файл — нет.
            or ErrorCodes.SchemaCompileFailed or ErrorCodes.ManifestNotFound
            or ErrorCodes.ManifestInvalid or ErrorCodes.SchemaNoXsd
            or ErrorCodes.SchemaMultipleRoots or ErrorCodes.SchemaXslInvalid
            or ErrorCodes.ZipUnsafePath
            // Файл не разбирается: XML с DOCTYPE, чужая редакция, не тот формат.
            or ErrorCodes.InvalidXml or ErrorCodes.ImportParseFailed or ErrorCodes.ImportUnknownVersion
            => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status400BadRequest,
    };

    private static string TitleFor(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => "Требуется вход",
        StatusCodes.Status403Forbidden => "Недостаточно прав",
        StatusCodes.Status422UnprocessableEntity => "Запрос не может быть выполнен",
        StatusCodes.Status413PayloadTooLarge => "Файл слишком большой",
        StatusCodes.Status415UnsupportedMediaType => "Тип файла не поддерживается",
        StatusCodes.Status404NotFound => "Не найдено",
        StatusCodes.Status409Conflict => "Конфликт состояния",
        StatusCodes.Status429TooManyRequests => "Слишком много запросов",
        StatusCodes.Status503ServiceUnavailable => "Сервис временно недоступен",
        _ => "Некорректный запрос",
    };
}
