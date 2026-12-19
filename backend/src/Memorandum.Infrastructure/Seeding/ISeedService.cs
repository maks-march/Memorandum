using Memorandum.Application.Common;

namespace Memorandum.Infrastructure.Seeding;

/// <summary>Наполнение пустой базы: администратор, организация, схемы, демо-проект.</summary>
/// <remarks>
/// Повторный запуск безопасен: записи ищутся по естественным ключам
/// (email, код версии, название проекта) и не создаются второй раз.
/// </remarks>
public interface ISeedService
{
    Task<Result<SeedReport>> RunAsync(SeedData data, CancellationToken cancellationToken = default);
}
