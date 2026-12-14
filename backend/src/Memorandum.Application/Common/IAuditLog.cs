using Memorandum.Domain.Admin;

namespace Memorandum.Application.Common;

/// <summary>Запись аудита из сценария: действие фиксируется вместе с изменением.</summary>
public interface IAuditLog
{
    /// <summary>
    /// Добавляет запись без сохранения: она уходит в БД тем же <c>SaveChanges</c>,
    /// что и само действие, — журнал не расходится с состоянием.
    /// </summary>
    void Record(
        string entity,
        long? entityId,
        AuditAction action,
        long? organizationId = null,
        object? payload = null);
}
