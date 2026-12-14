using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Admin;

namespace Memorandum.Infrastructure.Persistence.Repositories;

/// <inheritdoc />
public sealed class AdminLogRepository(AppDbContext db) : IAdminLogRepository
{
    public async Task<AdminLogPage<AuditEntryItem>> GetAuditAsync(
        string? entity,
        long? entityId,
        long? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var entries = db.AuditEntries.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(entity))
            entries = entries.Where(entry => entry.Entity == entity.Trim());

        if (entityId is { } id)
            entries = entries.Where(entry => entry.EntityId == id);

        if (userId is { } author)
            entries = entries.Where(entry => entry.UserId == author);

        var total = await entries.CountAsync(cancellationToken);

        // Имена автора и организации подтягиваются соединением: журнал показывает их
        // в каждой строке, а не идентификаторами.
        var rows = await entries
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenByDescending(entry => entry.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(entry => new AuditEntryItem(
                entry,
                db.Users
                    .Where(user => user.Id == entry.UserId)
                    .Select(user => user.FullName)
                    .FirstOrDefault(),
                db.Organizations
                    .Where(organization => organization.Id == entry.OrganizationId)
                    .Select(organization => organization.Name)
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);

        return new AdminLogPage<AuditEntryItem>(rows, total);
    }

    public async Task<AdminLogPage<AppError>> GetErrorsAsync(
        AppErrorLevel? level,
        DateTime? from,
        DateTime? to,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var errors = db.AppErrors.AsNoTracking();

        if (level is { } severity)
            errors = errors.Where(error => error.Level == severity);

        if (from is { } start)
            errors = errors.Where(error => error.LastOccurredAt >= start);

        if (to is { } end)
            errors = errors.Where(error => error.LastOccurredAt <= end);

        var total = await errors.CountAsync(cancellationToken);

        var rows = await errors
            .OrderByDescending(error => error.LastOccurredAt)
            .ThenByDescending(error => error.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new AdminLogPage<AppError>(rows, total);
    }
}
