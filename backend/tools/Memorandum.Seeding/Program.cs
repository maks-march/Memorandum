using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Memorandum.Application;
using Memorandum.Infrastructure;
using Memorandum.Infrastructure.Persistence;
using Memorandum.Infrastructure.Seeding;

// Наполнение базы по файлу сидов: администратор, организация, версии схем,
// демо-проект. Запускается отдельно от API — ни при старте, ни в проде
// сиды сами не применяются.
//
//   dotnet run --project backend/tools/Memorandum.Seeding
//   dotnet run --project backend/tools/Memorandum.Seeding -- infra/seed-data.json
//
// Файл ищется в аргументе, затем в Seed:DataFile (переменная Seed__DataFile),
// затем в infra/seed-data.json от текущего каталога и от каталога сборки.

var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";

var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile($"appsettings.{environment}.json", optional: true)
    .AddEnvironmentVariables()
    .Build();

var seedOptions = configuration.GetSection(SeedOptions.SectionName).Get<SeedOptions>() ?? new SeedOptions();
var path = SeedDataFile.Resolve(args.FirstOrDefault() ?? seedOptions.DataFile);

if (path is null)
{
    Console.Error.WriteLine(
        "Файл сидов не найден. Укажите путь аргументом, переменной Seed__DataFile " +
        "или положите infra/seed-data.json в каталог запуска.");
    return 2;
}

// Api-слой нужен ради окружения: в Production инфраструктура проверяет настройки.
var host = new HostEnvironment(environment);

var services = new ServiceCollection();

// Инструмент печатает итог сам: SQL-лог EF здесь только мешает.
services.AddLogging(builder => builder
    .SetMinimumLevel(LogLevel.Warning)
    .AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.None)
    // Строки подключения и сообщения провайдера не нужны в выводе инструмента.
    .AddFilter("Microsoft.EntityFrameworkCore.Database.Connection", LogLevel.None)
    .AddSimpleConsole(options => options.SingleLine = true));

services.AddSingleton<IHostEnvironment>(host);
services.AddSingleton(TimeProvider.System);
services.AddInfrastructure(configuration, host);
services.AddApplication();

await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();

SeedData? data;

try
{
    data = await JsonSerializer.DeserializeAsync<SeedData>(
        File.OpenRead(path),
        new JsonSerializerOptions(JsonSerializerDefaults.Web));
}
catch (JsonException exception)
{
    Console.Error.WriteLine($"Файл сидов не разобран ({path}): {exception.Message}");
    return 2;
}

if (data is null)
{
    Console.Error.WriteLine($"Файл сидов пуст: {path}");
    return 2;
}

// Только читающая проверка: сиды не создают схему и не запускают миграции.
var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

try
{
    var pending = (await context.Database.GetPendingMigrationsAsync()).ToArray();

    if (pending.Length > 0)
    {
        Console.Error.WriteLine(
            $"Схема БД не готова: есть неприменённые миграции ({pending.Length}). " +
            "Сначала запустите ./infra/migrations.sh apply, затем повторите ./infra/seed.sh.");
        return 2;
    }

    var connection = context.Database.GetDbConnection();
    await connection.OpenAsync();
    var requiredTables = context.Model.GetEntityTypes()
        .Select(entity => (Name: entity.GetTableName(), Schema: entity.GetSchema() ?? "public"))
        .Where(table => !string.IsNullOrWhiteSpace(table.Name))
        .Distinct()
        .ToArray();
    var missingTables = new List<string>();

    foreach (var table in requiredTables)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT to_regclass(@table_name) IS NOT NULL";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "table_name";
        parameter.Value = $"{table.Schema}.{table.Name}";
        command.Parameters.Add(parameter);

        if (await command.ExecuteScalarAsync() is not true)
            missingTables.Add(table.Name!);
    }

    if (missingTables.Count > 0)
    {
        Console.Error.WriteLine(
            "Схема БД не готова или не содержит все таблицы приложения. " +
            "Сначала запустите ./infra/migrations.sh apply, затем повторите ./infra/seed.sh.");
        return 2;
    }
}
catch (Exception)
{
    Console.Error.WriteLine(
        "Не удалось проверить готовность схемы БД. Проверьте доступность PostgreSQL и строку подключения, " +
        "затем запустите ./infra/migrations.sh apply и повторите ./infra/seed.sh.");
    return 2;
}

var seedService = scope.ServiceProvider.GetService<ISeedService>();

if (seedService is null)
{
    Console.Error.WriteLine(
        "Сиды не зарегистрированы: инструмент ждёт Seed__Enabled=true. " +
        "infra/seed.sh выставляет флаг сам.");
    return 2;
}

var result = await seedService.RunAsync(data);

if (result.IsFailure)
{
    Console.Error.WriteLine($"Сиды не применены: {result.Error.Code} — {result.Error.Message}");
    return 1;
}

var report = result.Value;

Console.WriteLine(
    $"Сиды применены ({path}): организации +{report.OrganizationsCreated}, " +
    $"пользователи +{report.UsersCreated} (уже были: {report.UsersSkipped}), " +
    $"справочники +{report.DictionariesCreated}, " +
    $"версии схем +{report.SchemaVersionsCreated}, " +
    $"проекты +{report.ProjectsCreated}, документы +{report.DocumentsCreated}.");

if (report.IsEmpty)
    Console.WriteLine("Новых записей нет: файл уже применён.");

return 0;

/// <summary>Окружение для инфраструктуры: имя берётся из ASPNETCORE_ENVIRONMENT.</summary>
internal sealed class HostEnvironment(string environmentName) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = environmentName;

    public string ApplicationName { get; set; } = "Memorandum.Seeding";

    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
