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
    /// <summary>Сводные счётчики панели сервисного администратора.</summary>
    Task<Result<AdminStatsDto>> GetStatsAsync(CancellationToken cancellationToken = default);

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

    /// <summary>Все пользователи сервиса с организацией и ролью: экран «Пользователи».</summary>
    Task<Result<IReadOnlyList<AdminUserDto>>> GetUsersAsync(
        AdminUserRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Блокировка и разблокировка учётной записи.</summary>
    Task<Result<AdminUserDto>> SetUserActiveAsync(
        long userId,
        bool isActive,
        CancellationToken cancellationToken = default);

    /// <summary>Удаление версии схемы: запрещено, пока по ней есть документы.</summary>
    Task<Result> DeleteSchemaVersionAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>Журнал действий: кто, что и когда сделал.</summary>
    Task<Result<AdminPageDto<AdminAuditEntryDto>>> GetAuditAsync(
        AdminAuditRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Журнал ошибок приложения: уровень, код, путь и число повторов.</summary>
    Task<Result<AdminPageDto<AdminErrorDto>>> GetErrorsAsync(
        AdminErrorRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Страница админского перечня.</summary>
public sealed record AdminStatsDto(int Organizations, int Users, int Projects, int Documents, int Schemas);

public sealed record AdminPageDto<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>Пользователь в админском перечне: организация и роль — его текущее участие.</summary>
/// <param name="Id">Идентификатор.</param>
/// <param name="FullName">ФИО.</param>
/// <param name="Email">Адрес входа.</param>
/// <param name="OrganizationId">Текущая организация; <c>null</c> — нет участия.</param>
/// <param name="OrganizationName">Название организации.</param>
/// <param name="Role">Роль в организации кодом домена.</param>
/// <param name="IsActive">Учётная запись открыта.</param>
/// <param name="IsServiceAdmin">Администратор сервиса.</param>
/// <param name="CreatedAt">Когда заведена учётная запись.</param>
public sealed record AdminUserDto(
    long Id,
    string FullName,
    string Email,
    long? OrganizationId,
    string? OrganizationName,
    string? Role,
    bool IsActive,
    bool IsServiceAdmin,
    DateTime CreatedAt);

/// <summary>Фильтры перечня пользователей.</summary>
/// <param name="Search">Поиск по ФИО и адресу.</param>
/// <param name="OrganizationId">Организация; <c>null</c> — все.</param>
/// <param name="Role">Роль кодом домена.</param>
/// <param name="IsActive">Состояние учётной записи; <c>null</c> — все.</param>
public sealed record AdminUserRequest(
    string? Search = null,
    long? OrganizationId = null,
    string? Role = null,
    bool? IsActive = null);

/// <summary>Запись аудита для экрана журнала действий.</summary>
public sealed record AdminAuditEntryDto(
    long Id,
    string Entity,
    long? EntityId,
    string Action,
    string? UserName,
    string? OrganizationName,
    DateTime CreatedAt,
    string? PayloadJson = null);

/// <summary>Фильтры журнала действий.</summary>
public sealed record AdminAuditRequest(
    string? Entity = null,
    long? EntityId = null,
    long? UserId = null,
    int Page = 1,
    int PageSize = 20);

/// <summary>Ошибка приложения для экрана журнала ошибок.</summary>
public sealed record AdminErrorDto(
    long Id,
    string Level,
    string Code,
    string Message,
    string? Path,
    string? TraceId,
    int RepeatCount,
    DateTime LastOccurredAt);

/// <summary>Фильтры журнала ошибок.</summary>
public sealed record AdminErrorRequest(
    string? Level = null,
    DateTime? From = null,
    DateTime? To = null,
    int Page = 1,
    int PageSize = 20);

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
    bool IsDefault,
    bool IsPublic,
    string? RegistryCode,
    bool IsRunnable,
    string? CompileMessage,
    int DocumentsCount);

/// <summary>Фильтры админского перечня документов.</summary>
/// <param name="Status">Код статуса: <c>draft</c>, <c>verified</c>, <c>has_errors</c>, <c>archived</c>.</param>
/// <param name="Kind">Код вида документа.</param>
/// <param name="ProjectId">Проект: ограничивает перечень его документами.</param>
/// <param name="OrganizationId">Организация: тот же фильтр, что «Организация» на экране.</param>
/// <param name="SchemaCode">Код версии схемы.</param>
/// <param name="Search">Поиск по заголовку документа.</param>
/// <param name="Sort">Сортировка: lastUpdatedFirst, lastUpdatedLast, titleFirst, titleLast.</param>
/// <param name="Page">Страница, с единицы.</param>
/// <param name="PageSize">Размер страницы.</param>
public sealed record AdminDocumentRequest(
    string? Status = null,
    string? Kind = null,
    long? ProjectId = null,
    long? OrganizationId = null,
    string? SchemaCode = null,
    string? Search = null,
    string? Sort = null,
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
    DateTime UpdatedAt,
    // [fix(audit-2026-12-26-v2)] Передаём идентификатор организации, чтобы админка не сверяла принадлежность по строковому имени.
    long OrganizationId = 0);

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
