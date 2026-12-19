using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Users;

namespace Memorandum.Application.Abstractions;

/// <summary>Строка админского перечня пользователей: учётная запись и её участие.</summary>
public sealed record UserAdminItem(
    long Id,
    string FullName,
    string Email,
    long? OrganizationId,
    string? OrganizationName,
    string? Role,
    bool IsActive,
    bool IsServiceAdmin,
    DateTime CreatedAt);

/// <summary>Запросы к пользователям, нужные сценариям. Чтение — без отслеживания изменений.</summary>
public interface IUserRepository : IRepository<User>
{
    Task<bool> ExistsByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    /// <summary>Отслеживаемый пользователь: нужен сценариям, которые меняют состояние.</summary>
    Task<User?> GetByNormalizedEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);

    /// <summary>Отслеживаемый пользователь: нужен сценариям, которые меняют состояние.</summary>
    Task<User?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Пользователь без организации: сценарии админки сервиса.</summary>
    Task<User?> GetTrackedAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Пользователи сервиса с текущим участием: админский перечень «Пользователи».
    /// Участие берётся по выбранной организации пользователя.
    /// </summary>
    Task<IReadOnlyList<UserAdminItem>> GetAdminListAsync(
        string? search,
        long? organizationId,
        string? role,
        bool? isActive,
        CancellationToken cancellationToken = default);

    /// <summary>ФИО по идентификаторам: списки показывают ответственных без N+1.</summary>
    Task<IReadOnlyDictionary<long, string>> GetFullNamesAsync(
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default);
}
