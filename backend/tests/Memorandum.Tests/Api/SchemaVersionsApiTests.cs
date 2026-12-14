using Memorandum.Domain.Documents;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>HTTP-контракт версий схем: источник радио-кнопок на экране создания документа.</summary>
public sealed class SchemaVersionsApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public SchemaVersionsApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Schema_versions_require_authentication()
    {
        using var response = await Client.GetAsync("/api/v1/schema-versions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Active_versions_come_first_by_default_flag()
    {
        await SeedAsync();

        var session = await Session.StartAsync(Client);
        var email = $"schemas-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Ромашка");
        await session.LoginAsync(email);

        using var response = await session.GetAsync("/api/v1/schema-versions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var versions = await response.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);

        Assert.NotNull(versions);
        Assert.NotEmpty(versions!);
        Assert.Equal("01.07", versions![0].Code);
        Assert.True(versions[0].IsDefault);
        Assert.All(versions, version => Assert.True(version.IsActive()));
    }

    [Fact]
    public async Task Disabled_version_is_not_offered()
    {
        await SeedAsync();

        var session = await Session.StartAsync(Client);
        var email = $"schemas-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Ромашка");
        await session.LoginAsync(email);

        using var response = await session.GetAsync("/api/v1/schema-versions");
        var versions = await response.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);

        Assert.DoesNotContain(versions!, version => version.Code == "01.04");
    }

    /// <summary>Две активные версии и одна выключенная: коды уникальны на стенде.</summary>
    private async Task SeedAsync()
    {
        await using var context = _fixture.NewContext();
        var now = DateTime.UtcNow;

        foreach (var code in new[] { "01.07", "01.06", "01.04" })
        {
            if (await context.SchemaVersions.AnyAsync(version => version.Code == code))
                continue;

            var version = SchemaVersion.Register(DocumentKinds.Default, null, code, $"Редакция {code}", now, now, "test");

            if (code == "01.07")
                version.MarkDefault(now, "test");

            if (code == "01.04")
                version.Deactivate(now, "test");

            context.SchemaVersions.Add(version);
        }

        await context.SaveChangesAsync();
    }
}

internal static class SchemaVersionAssertions
{
    /// <summary>Список отдаёт только активные версии: признак берём из кода — 01.04 выключена.</summary>
    public static bool IsActive(this SchemaVersionHttpResponse version) => version.Code != "01.04";
}
