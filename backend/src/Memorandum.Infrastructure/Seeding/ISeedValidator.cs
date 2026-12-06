using Memorandum.Application.Common;

namespace Memorandum.Infrastructure.Seeding;

/// <summary>Проверка файла сидов до первой записи в базу.</summary>
/// <remarks>
/// Ошибки собираются целиком: правящий файл должен увидеть все проблемы сразу,
/// а не по одной за запуск.
/// </remarks>
public interface ISeedValidator
{
    Result Validate(SeedData data);
}
