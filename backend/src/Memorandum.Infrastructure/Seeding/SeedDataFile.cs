namespace Memorandum.Infrastructure.Seeding;

/// <summary>Поиск файла сидов: относительный путь ищется вверх от каталога запуска.</summary>
/// <remarks>
/// API запускают из разных мест (каталог проекта, корень репозитория, контейнер),
/// а файл лежит в infra/. Поэтому путь ищется вверх по дереву каталогов.
/// </remarks>
public static class SeedDataFile
{
    /// <summary>Путь по умолчанию: infra/seed-data.json рядом с репозиторием.</summary>
    public const string DefaultRelativePath = "infra/seed-data.json";

    /// <summary>Найденный файл или <c>null</c>, если ни один путь не существует.</summary>
    public static string? Resolve(string? candidate, string? startDirectory = null)
    {
        var relative = string.IsNullOrWhiteSpace(candidate) ? DefaultRelativePath : candidate;

        if (Path.IsPathRooted(relative))
            return File.Exists(relative) ? relative : null;

        var directory = new DirectoryInfo(startDirectory ?? Directory.GetCurrentDirectory());

        while (directory is not null)
        {
            var path = Path.Combine(directory.FullName, relative);

            if (File.Exists(path))
                return path;

            directory = directory.Parent;
        }

        return null;
    }
}
