using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Memorandum.Application.Common;

namespace Memorandum.Infrastructure.Seeding;

/// <summary>Демо-данные при старте API: только Development и только если включены.</summary>
/// <remarks>
/// Бэкенд, поднятый локально, должен сразу принимать вход admin/admin — без
/// отдельной команды. Записи создаются через <see cref="ISeedService"/>,
/// который ищет их по естественным ключам, поэтому повторные старты ничего
/// не дублируют, а отсутствие файла не мешает приложению работать.
/// </remarks>
public sealed class SeedStartup(
    ISeedService seedService,
    IOptions<SeedOptions> options,
    IHostEnvironment environment,
    ILogger<SeedStartup> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task ApplyAsync(CancellationToken cancellationToken = default)
    {
        var settings = options.Value;

        if (!settings.ShouldApplyOnStartup(environment.EnvironmentName))
            return;

        var path = SeedDataFile.Resolve(settings.DataFile);

        if (path is null)
        {
            logger.LogWarning(
                "Сиды включены, но файл не найден ({File}) — демо-данные не применены.",
                settings.DataFile ?? SeedDataFile.DefaultRelativePath);
            return;
        }

        SeedData? data;

        try
        {
            await using var stream = File.OpenRead(path);

            data = await JsonSerializer.DeserializeAsync<SeedData>(stream, Json, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            // Ошибка в демо-файле не должна мешать запуску сервиса: он поднимется,
            // а причина останется в логе.
            logger.LogError(exception, "Файл сидов не прочитан: {File}", path);
            return;
        }

        if (data is null)
        {
            logger.LogWarning("Файл сидов пуст: {File}", path);
            return;
        }

        Result<SeedReport> result;

        try
        {
            result = await seedService.RunAsync(data, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Сиды не применены: {File}", path);
            return;
        }

        if (result.IsFailure)
        {
            logger.LogError(
                "Сиды не применены: {Code} — {Message}",
                result.Error.Code,
                result.Error.Message);
            return;
        }

        var report = result.Value;

        if (report.IsEmpty)
        {
            logger.LogInformation("Сиды: демо-данные уже на месте ({File})", path);
            return;
        }

        logger.LogInformation(
            "Сиды применены ({File}): организации +{Organizations}, пользователи +{Users}, " +
            "справочники +{Dictionaries}, версии схем +{Schemas}, проекты +{Projects}, документы +{Documents}",
            path,
            report.OrganizationsCreated,
            report.UsersCreated,
            report.DictionariesCreated,
            report.SchemaVersionsCreated,
            report.ProjectsCreated,
            report.DocumentsCreated);
    }
}
