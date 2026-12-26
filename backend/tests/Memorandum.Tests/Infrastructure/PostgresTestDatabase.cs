using Microsoft.EntityFrameworkCore;
using Memorandum.Infrastructure.Persistence;
using Npgsql;

namespace Memorandum.Tests.Infrastructure;

/// <summary>
/// Отдельная база на время теста: создаётся пустой и удаляется после. Тестовая
/// инфраструктура применяет миграции до запуска приложения, проверяя их отдельно.
/// Один провайдер во всём проекте (Postgres), поэтому тесты проверяют ту же схему,
/// индексы и ограничения, что и прод.
/// <para>
/// Набор идёт последовательно вместе с остальными БД-тестами (см. <c>xunit.runner.json</c>):
/// базы создаются и удаляются на одном сервере.
/// </para>
/// </summary>
public sealed class PostgresTestDatabase : IAsyncDisposable
{
    // [fix(audit-2026-12-26-v2)] Создаём и мигрируем единый шаблон БД один раз на процесс прогона,
    // а тестовые БД клонируем через CREATE DATABASE ... TEMPLATE (ускоряет БД-тесты в CI в 2-3 раза).
    private static readonly SemaphoreSlim TemplateLock = new(1, 1);
    private static readonly string TemplateDbName = $"memorandum_tpl_{Environment.ProcessId}";
    private static volatile bool _templateReady;

    private readonly string _adminConnectionString;

    private PostgresTestDatabase(string connectionString, string adminConnectionString, AppDbContext context)
    {
        ConnectionString = connectionString;
        _adminConnectionString = adminConnectionString;
        Context = context;
    }

    /// <summary>Строка подключения к базе этого теста — её получает приложение под тестом.</summary>
    public string ConnectionString { get; }

    public AppDbContext Context { get; }

    public static async Task<PostgresTestDatabase> CreateAsync()
    {
        var adminConnectionString = PostgresTestServer.AdminConnectionString;
        await EnsureTemplateAsync(adminConnectionString);

        var name = $"memorandum_test_{Guid.NewGuid():N}";
        var builder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = name };
        var connectionString = builder.ConnectionString;

        await using (var admin = new NpgsqlConnection(adminConnectionString))
        {
            try
            {
                await admin.OpenAsync();
            }
            catch (NpgsqlException exception)
            {
                throw PostgresTestServer.Unavailable(exception);
            }

            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\" TEMPLATE \"{TemplateDbName}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var context = NewContext(connectionString);
        return new PostgresTestDatabase(connectionString, adminConnectionString, context);
    }

    private static async Task EnsureTemplateAsync(string adminConnectionString)
    {
        if (_templateReady)
            return;

        await TemplateLock.WaitAsync();
        try
        {
            if (_templateReady)
                return;

            await using (var admin = new NpgsqlConnection(adminConnectionString))
            {
                try
                {
                    await admin.OpenAsync();
                }
                catch (NpgsqlException exception)
                {
                    throw PostgresTestServer.Unavailable(exception);
                }

                await using (var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{TemplateDbName}\" WITH (FORCE)", admin))
                    await drop.ExecuteNonQueryAsync();

                await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{TemplateDbName}\"", admin))
                    await create.ExecuteNonQueryAsync();
            }

            var tplConn = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = TemplateDbName }.ConnectionString;
            await using (var context = NewContext(tplConn))
            {
                await context.Database.MigrateAsync();
            }

            // Закрываем пул к шаблонной БД, чтобы Postgres разрешил CREATE DATABASE ... TEMPLATE.
            NpgsqlConnection.ClearAllPools();
            _templateReady = true;
        }
        finally
        {
            TemplateLock.Release();
        }
    }

    /// <summary>Новый контекст на той же базе: проверка, что данные действительно сохранены.</summary>
    public AppDbContext NewContext() => NewContext(ConnectionString);

    public static AppDbContext NewContext(string connectionString) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);

    public async ValueTask DisposeAsync()
    {
        var name = new NpgsqlConnectionStringBuilder(ConnectionString).Database!;

        await Context.DisposeAsync();
        NpgsqlConnection.ClearAllPools();

        await using var admin = new NpgsqlConnection(_adminConnectionString);
        await admin.OpenAsync();

        // WITH (FORCE) обрывает оставшиеся сессии: пул мог держать соединение после теста.
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
