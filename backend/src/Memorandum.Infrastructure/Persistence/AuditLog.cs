using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Domain.Admin;

namespace Memorandum.Infrastructure.Persistence;

/// <summary>Аудит в таблицу <c>audit_entries</c>: кто, что и когда сделал.</summary>
public sealed class AuditLog(AppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider) : IAuditLog
{
    public void Record(
        string entity,
        long? entityId,
        AuditAction action,
        long? organizationId = null,
        object? payload = null) =>
        db.AuditEntries.Add(
            AuditEntry.Create(
                entity,
                entityId,
                action,
                timeProvider.GetUtcNow().UtcDateTime,
                currentUser.Id,
                organizationId,
                payload,
                currentUser.Name));
}
