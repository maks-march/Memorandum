namespace Memorandum.Infrastructure.Seeding;

/// <summary>Настройки файла сидов для отдельной утилиты загрузки данных.</summary>
/// <remarks>Эти параметры не управляют запуском API: сиды применяются только явным запуском утилиты.</remarks>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    /// <summary>Включает регистрацию ручного сервиса сидов в контейнере инструмента.</summary>
    public bool? Enabled { get; init; }

    /// <summary>Путь к файлу сидов; пусто — infra/seed-data.json от корня репозитория.</summary>
    public string? DataFile { get; init; }

    /// <summary>Признак включения с учётом окружения.</summary>
    public bool IsEnabled(string environmentName) =>
        Enabled ?? string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
}
