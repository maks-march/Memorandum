namespace Memorandum.Infrastructure.Seeding;

/// <summary>Настройки сидов: включение, файл с данными и поведение при старте.</summary>
/// <remarks>
/// В Development сиды включены по умолчанию и применяются при старте API:
/// поднятый бэкенд сразу содержит администратора admin/admin и демо-данные.
/// В остальных окружениях по умолчанию выключены и никогда не запускаются
/// при старте, даже если файл задан: боевая база наполняется только явно.
/// </remarks>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    /// <summary>
    /// Включает сиды. <c>null</c> — значение по умолчанию для окружения:
    /// Development — включены, остальные — выключены.
    /// </summary>
    public bool? Enabled { get; init; }

    /// <summary>Путь к файлу сидов; пусто — infra/seed-data.json от корня репозитория.</summary>
    public string? DataFile { get; init; }

    /// <summary>Применять сиды при старте API (только Development).</summary>
    public bool ApplyOnStartup { get; init; } = true;

    /// <summary>Признак включения с учётом окружения.</summary>
    public bool IsEnabled(string environmentName) =>
        Enabled ?? string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);

    /// <summary>Применять ли сиды при старте: только включённые и только в Development.</summary>
    public bool ShouldApplyOnStartup(string environmentName) =>
        ApplyOnStartup
        && IsEnabled(environmentName)
        && string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
}
