using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Memorandum.Infrastructure.Seeding;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Users;
using Memorandum.Infrastructure.Persistence.Repositories;
using Memorandum.Infrastructure.Security;

namespace Memorandum.Tests.Infrastructure;

/// <summary>
/// Сиды на живой схеме: файл применяется целиком, повторный запуск ничего
/// не дублирует, ошибочный файл не оставляет следов.
/// </summary>
public sealed class SeedingTests
{
    private static readonly DateTime Now = TestHelpers.Now;

    [Fact]
    public async Task Seed_creates_admin_with_password_and_is_idempotent()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var service = Build(database);

        var first = await service.RunAsync(Data());

        Assert.True(first.IsSuccess, first.IsFailure ? first.Error.Message : null);
        Assert.Equal(1, first.Value.UsersCreated);
        Assert.Equal(2, first.Value.SchemaVersionsCreated);
        Assert.Equal(1, first.Value.ProjectsCreated);
        Assert.Equal(3, first.Value.DocumentsCreated);

        await using (var context = database.NewContext())
        {
            var user = await context.Users.SingleAsync(item => item.NormalizedEmail == "admin@example.ru");
            Assert.True(user.IsServiceAdmin);
            Assert.True(user.IsActive);

            var credential = await context.Credentials.SingleAsync(item => item.UserId == user.Id);
            Assert.NotEqual(
                Memorandum.Application.Abstractions.PasswordVerificationResult.Failed,
                new AspNetCorePasswordHasher().Verify(credential.PasswordHash, "admin"));

            var membership = await context.Memberships.SingleAsync(item => item.UserId == user.Id);
            Assert.Equal(OrganizationRole.OrgAdmin, membership.Role);
            Assert.Equal("Администратор", membership.Position);

            var version = await context.SchemaVersions.SingleAsync(item => item.Code == "01.07");
            Assert.True(version.IsDefault);
            Assert.True(version.IsActive);

            var documents = await context.Documents.ToListAsync();
            Assert.Equal(3, documents.Count);
            Assert.Contains(documents, document => document.Status == Memorandum.Domain.Documents.DocumentStatus.Verified);

            // «С ошибками» — результат проверки с замечанием, а не просто статус в файле.
            var failed = documents.Single(
                document => document.Status == Memorandum.Domain.Documents.DocumentStatus.HasErrors);
            Assert.Equal("Записка с замечаниями", failed.Title);

            // Демо-выгрузка: у проверенного документа есть артефакт со своим хешем.
            var verified = documents.Single(
                document => document.Status == Memorandum.Domain.Documents.DocumentStatus.Verified);
            var artifact = await context.XmlArtifacts.SingleAsync(item => item.DocumentId == verified.Id);
            Assert.Equal(Memorandum.Application.Documents.Xml.DocumentXmlBuilder.SerializerVersion, artifact.SerializerVersion);
            Assert.Equal(64, artifact.Sha256.Length);
            Assert.Contains("<", artifact.Content);
        }

        var second = await service.RunAsync(Data());

        Assert.True(second.IsSuccess);
        Assert.True(second.Value.IsEmpty);

        await using (var context = database.NewContext())
        {
            Assert.Equal(1, await context.Users.CountAsync());
            Assert.Equal(1, await context.Organizations.CountAsync());
            Assert.Equal(2, await context.SchemaVersions.CountAsync());
            Assert.Equal(1, await context.Projects.CountAsync());
            Assert.Equal(3, await context.Documents.CountAsync());
        }
    }

    [Fact]
    public async Task Invalid_file_is_rejected_before_any_write()
    {
        await using var database = await PostgresTestDatabase.CreateAsync();
        var service = Build(database);

        var broken = Data() with
        {
            Users = [new SeedUser("admin@example.ru", "admin", "Администратор", null, "SuperUser", true)],
        };

        var result = await service.RunAsync(broken);

        Assert.True(result.IsFailure);
        Assert.Contains("роль", result.Error.Message, StringComparison.OrdinalIgnoreCase);

        await using var context = database.NewContext();
        Assert.Equal(0, await context.Users.CountAsync());
        Assert.Equal(0, await context.Organizations.CountAsync());
    }

    [Fact]
    public void Seeding_is_registered_by_default_in_development()
    {
        // Поднятый бэкенд в dev сразу принимает admin/admin: отдельной команды нет.
        using var factory = new MemorandumApiFactory { Settings = WithoutSeedFlag() };
        using var scope = factory.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<ISeedService>());
        Assert.NotNull(scope.ServiceProvider.GetService<SeedStartup>());
    }

    [Fact]
    public void Seeding_can_be_switched_off_explicitly()
    {
        var settings = WithoutSeedFlag();
        settings["Seed:Enabled"] = "false";

        using var factory = new MemorandumApiFactory { Settings = settings };
        using var scope = factory.Services.CreateScope();

        Assert.Null(scope.ServiceProvider.GetService<ISeedService>());
    }

    [Fact]
    public void Startup_seeding_is_development_only()
    {
        // Флаг включён, но вне Development старт базу не наполняет: боевые данные —
        // только осознанным запуском инструмента.
        var enabled = new SeedOptions { Enabled = true, ApplyOnStartup = true };

        Assert.True(enabled.ShouldApplyOnStartup("Development"));
        Assert.False(enabled.ShouldApplyOnStartup("Production"));
        Assert.False(enabled.ShouldApplyOnStartup("Staging"));
    }

    [Fact]
    public void Startup_seeding_respects_flag_and_startup_switch()
    {
        Assert.False(new SeedOptions { Enabled = false }.ShouldApplyOnStartup("Development"));
        Assert.False(new SeedOptions { ApplyOnStartup = false }.ShouldApplyOnStartup("Development"));
    }

    /// <summary>Настройки стенда без флага сидов: значение берётся по умолчанию для окружения.</summary>
    private static Dictionary<string, string?> WithoutSeedFlag() =>
        new()
        {
            ["Database:Provider"] = "Postgres",
            ["Mock:Enabled"] = "true",
            ["PasswordReset:CodePepper"] = "test-pepper",
            ["Invitations:CodePepper"] = "test-pepper",
            ["Redis:Configuration"] = "localhost:6379,abortConnect=false,connectTimeout=1000",
            ["RateLimit:AuthPermitLimit"] = "1000",
            ["RateLimit:GlobalPermitLimit"] = "1000",
        };

    private static SeedService Build(PostgresTestDatabase database)
    {
        var context = database.NewContext();

        return new SeedService(
            new SeedValidator(),
            new UserRepository(context),
            new OrganizationRepository(context),
            new ProjectRepository(context),
            new DocumentRepository(context),
            new SchemaVersionRepository(context),
            new DictionaryRepository(context),
            new CredentialRepository(context),
            new AspNetCorePasswordHasher(),
            new UnitOfWork(context),
            new TestTimeProvider(Now));
    }

    private static SeedData Data() => new(
        new SeedOrganization("ООО «Проект»", "6671000000", "667101001", "1026600000000", "г. Екатеринбург"),
        [new SeedUser("admin@example.ru", "admin", "Администратор Сервиса", "Администратор", "OrgAdmin", true)],
        [
            new SeedSchemaVersion("01.06", "Редакция 01.06", new DateTime(2026, 1, 29, 0, 0, 0, DateTimeKind.Utc), false, true),
            new SeedSchemaVersion("01.07", "Редакция 01.07", new DateTime(2026, 6, 11, 0, 0, 0, DateTimeKind.Utc), true, true),
        ],
        [
            new SeedProject(
                "Жилой комплекс № 1",
                "Многоквартирный жилой дом",
                "Construction",
                "NonIndustrial",
                "г. Екатеринбург, ул. Ленина, 15",
                "1234-ПЗ",
                [
                    // У проверенного документа есть содержимое: по нему собирается демо-выгрузка.
                    new SeedDocument("Пояснительная записка", "01.07", "verified", """{"object":{"name":"Дом"}}"""),
                    new SeedDocument("Записка - ред. 2", "01.07", "draft"),
                    new SeedDocument("Записка с замечаниями", "01.07", "has_errors"),
                ]),
        ]);
}
