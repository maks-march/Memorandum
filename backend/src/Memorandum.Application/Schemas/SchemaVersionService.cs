using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;

namespace Memorandum.Application.Schemas;

public sealed class SchemaVersionService(
    ISchemaVersionRepository schemas,
    IOrganizationRepository organizations,
    ICurrentUser currentUser) : ISchemaVersionService
{
    public async Task<Result<IReadOnlyList<SchemaVersionDto>>> GetActiveAsync(
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Id is not { } userId)
            return Result<IReadOnlyList<SchemaVersionDto>>.Failure(
                Error.Business(ErrorCodes.InvalidCredentials, "Требуется вход."));

        // Список версий нужен только внутри организации: пользователю без неё
        // незачем знать, по каким схемам работает сервис.
        var membership = await organizations.GetActiveMembershipAsync(userId, cancellationToken);

        if (membership is null)
            return Result<IReadOnlyList<SchemaVersionDto>>.Failure(
                Error.Business(ErrorCodes.Forbidden, "Пользователь не состоит в организации."));

        var versions = await schemas.GetActiveAsync(cancellationToken);

        // Версия по умолчанию — первая в списке: интерфейс подписывает её «актуальная».
        var items = versions
            .OrderByDescending(version => version.IsDefault)
            .ThenByDescending(version => version.EffectiveFrom)
            .Select(version => new SchemaVersionDto(
                version.Code,
                version.Title,
                version.EffectiveFrom,
                version.IsDefault))
            .ToArray();

        return Result<IReadOnlyList<SchemaVersionDto>>.Success(items);
    }
}
