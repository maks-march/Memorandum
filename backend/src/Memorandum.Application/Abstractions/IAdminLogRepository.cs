using Memorandum.Domain.Admin;

namespace Memorandum.Application.Abstractions;

/// <summary>Страница журнала: записи и общее количество по фильтру.</summary>
public sealed record AdminLogPage<T>(IReadOnlyList<T> Items, int Total);

/// <summary>Запись аудита для журнала: к ней приписаны имена автора и организации.</summary>
public sealed record AuditEntryItem(
    AuditEntry Entry,
    string? UserName,
    string? OrganizationName);

/// <summary>
/// Журналы сервиса: действия в аудите и ошибки приложения. Только чтение —
/// записи журналов создаются обработчиками, а не админкой.
/// </summary>
public interface IAdminLogRepository
{
    Task<AdminLogPage<AuditEntryItem>> GetAuditAsync(
        string? entity,
        long? entityId,
        long? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<AdminLogPage<AppError>> GetErrorsAsync(
        AppErrorLevel? level,
        DateTime? from,
        DateTime? to,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
}
