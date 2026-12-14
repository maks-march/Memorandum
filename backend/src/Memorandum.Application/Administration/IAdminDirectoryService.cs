using Memorandum.Application.Common;

namespace Memorandum.Application.Administration;

/// <summary>
/// Перечни сервисного администратора: версии схем, документы и организации всех
/// организаций, исключение сотрудника из организации.
/// </summary>
/// <remarks>
/// Экраны админки показывают то, чего не видит организация: скрытые и снятые версии,
/// документы и организации целиком. Поэтому каждый вызов проверяет, что вошёл
/// администратор сервиса, и отвечает 403 остальным.
/// </remarks>
public interface IAdminDirectoryService
{
    /// <summary>Все версии схем, включая скрытые и снятые: перечень админки.</summary>
    Task<Result<IReadOnlyList<AdminSchemaVersionDto>>> GetSchemaVersionsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Документы всех организаций с фильтрами и страницей.</summary>
    Task<Result<AdminDocumentPageDto>> GetDocumentsAsync(
        AdminDocumentRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Организации со счётчиками сотрудников, проектов и документов.</summary>
    Task<Result<IReadOnlyList<AdminOrganizationDto>>> GetOrganizationsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Исключение сотрудника из организации: участие становится неактивным.</summary>
    Task<Result> RemoveMemberAsync(long userId, CancellationToken cancellationToken = default);
}

/// <summary>Версия схемы в админском перечне.</summary>
/// <param name="Code">Код версии.</param>
/// <param name="Title">Название редакции.</param>
/// <param name="Kind">Вид документа: код для запросов.</param>
/// <param name="KindTitle">Название вида для подписи.</param>
/// <param name="EffectiveFrom">С какой даты действует.</param>
/// <param name="EffectiveTo">Последняя дата действия; <c>null</c> — бессрочно.</param>
/// <param name="PublishedAt">Когда опубликован комплект; <c>null</c> — не опубликован.</param>
/// <param name="UploadedByName">Кто загрузил комплект.</param>
/// <param name="IsActive">Версия доступна для новых документов.</param>
/// <param name="IsPublic">Версия видна организациям.</param>
/// <param name="RegistryCode">Код в реестре Минстроя.</param>
/// <param name="IsRunnable">Комплект собран и каталог полей прочитан.</param>
/// <param name="CompileMessage">Ошибка последней сборки; <c>null</c> — ошибок нет.</param>
/// <param name="DocumentsCount">Сколько документов заполняется по версии.</param>
public sealed record AdminSchemaVersionDto(
    string Code,
    string Title,
    string Kind,
    string KindTitle,
    DateTime EffectiveFrom,
    DateTime? EffectiveTo,
    DateTime? PublishedAt,
    string? UploadedByName,
    bool IsActive,
    bool IsPublic,
    string? RegistryCode,
    bool IsRunnable,
    string? CompileMessage,
    int DocumentsCount);

/// <summary>Фильтры админского перечня документов.</summary>
/// <param name="Status">Код статуса: <c>draft</c>, <c>verified</c>, <c>has_errors</c>, <c>archived</c>.</param>
/// <param name="Kind">Код вида документа.</param>
/// <param name="ProjectId">Проект: ограничивает перечень его документами.</param>
/// <param name="Search">Поиск по заголовку документа.</param>
/// <param name="Page">Страница, с единицы.</param>
/// <param name="PageSize">Размер страницы.</param>
public sealed record AdminDocumentRequest(
    string? Status = null,
    string? Kind = null,
    long? ProjectId = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 20);

/// <summary>Строка админского перечня документов: организация и проект видны сразу.</summary>
public sealed record AdminDocumentDto(
    long Id,
    long ProjectId,
    string ProjectName,
    string OrganizationName,
    string Title,
    string? Author,
    string Status,
    string SchemaCode,
    string Kind,
    string KindTitle,
    DateTime UpdatedAt);

/// <summary>Страница админского перечня документов.</summary>
public sealed record AdminDocumentPageDto(
    IReadOnlyList<AdminDocumentDto> Items,
    int Total,
    int Page,
    int PageSize);

/// <summary>Организация в админском перечне.</summary>
/// <param name="Id">Идентификатор организации.</param>
/// <param name="Name">Название.</param>
/// <param name="AdminName">Администратор организации для подписи в строке.</param>
/// <param name="IsActive">Организация принимает участие в работе.</param>
/// <param name="MembersCount">Сколько сотрудников в организации.</param>
/// <param name="ProjectsCount">Сколько проектов.</param>
/// <param name="DocumentsCount">Сколько документов.</param>
public sealed record AdminOrganizationDto(
    long Id,
    string Name,
    string? AdminName,
    bool IsActive,
    int MembersCount,
    int ProjectsCount,
    int DocumentsCount);
