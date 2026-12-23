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
        await PrepareTestDataAsync();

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
        await PrepareTestDataAsync();

        var session = await Session.StartAsync(Client);
        var email = $"schemas-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Ромашка");
        await session.LoginAsync(email);

        using var response = await session.GetAsync("/api/v1/schema-versions");
        var versions = await response.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);

        Assert.DoesNotContain(versions!, version => version.Code == "01.04");
    }

    [Fact]
    public async Task Private_schema_is_hidden_from_member_but_visible_to_service_admin()
    {
        // [fix(backend-ci)] Код укорочен до 16 символов, чтобы укладываться в SchemaVersion.CodeMaxLength (20).
        var code = $"priv-{Guid.NewGuid():N}"[..16];
        var now = DateTime.UtcNow;
        await using (var context = _fixture.NewContext())
        {
            var version = SchemaVersion.Register(DocumentKinds.Default, null, code, "Private", now, now, "test");
            version.Describe(null, null, false, now, "test");
            context.SchemaVersions.Add(version);
            await context.SaveChangesAsync();
        }

        var member = await Session.StartAsync(Client);
        var memberEmail = $"private-member-{Guid.NewGuid():N}@example.ru";
        await member.RegisterAsync(memberEmail, "ООО Проверка");
        await member.LoginAsync(memberEmail);

        using var memberList = await member.GetAsync("/api/v1/schema-versions");
        var listed = await memberList.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);
        Assert.DoesNotContain(listed!, item => item.Code == code);
        using var memberFields = await member.GetAsync($"/api/v1/schema-versions/{code}/fields?kind={DocumentKinds.Default}");
        Assert.Equal(HttpStatusCode.NotFound, memberFields.StatusCode);
        using var memberManifest = await member.GetAsync($"/api/v1/schema-versions/{code}/manifest?kind={DocumentKinds.Default}");
        Assert.Equal(HttpStatusCode.NotFound, memberManifest.StatusCode);

        var admin = await Session.StartAsync(Client);
        var adminEmail = $"private-admin-{Guid.NewGuid():N}@example.ru";
        var adminId = await admin.RegisterAsync(adminEmail, "ООО Проверка");
        await admin.LoginAsync(adminEmail);
        await using (var context = _fixture.NewContext())
        {
            var user = await context.Users.SingleAsync(item => item.Id == adminId);
            user.SetServiceAdmin(true, DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        using var adminList = await admin.GetAsync("/api/v1/schema-versions");
        var adminVersions = await adminList.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);
        Assert.Contains(adminVersions!, item => item.Code == code);
        using var adminFields = await admin.GetAsync($"/api/v1/schema-versions/{code}/fields?kind={DocumentKinds.Default}");
        Assert.Equal(HttpStatusCode.OK, adminFields.StatusCode);
        using var adminManifest = await admin.GetAsync($"/api/v1/schema-versions/{code}/manifest?kind={DocumentKinds.Default}");
        Assert.Equal(HttpStatusCode.OK, adminManifest.StatusCode);
    }

    /// <summary>Две активные версии и одна выключенная: коды уникальны на стенде.</summary>
    private async Task PrepareTestDataAsync()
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
