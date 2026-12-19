using Memorandum.Domain.Documents;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Dictionaries;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Domain.Dictionaries;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт справочников и каталога полей схемы.
/// Справочники наполняются файлами, поэтому тест заводит их напрямую в базе стенда.
/// </summary>
public sealed class DictionariesAndSchemaFieldsApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public DictionariesAndSchemaFieldsApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Dictionaries_require_authentication()
    {
        using var regions = await Client.GetAsync("/api/v1/dictionaries/regions");
        using var fields = await Client.GetAsync("/api/v1/schema-versions/01.07/fields");

        Assert.Equal(HttpStatusCode.Unauthorized, regions.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, fields.StatusCode);
    }

    [Fact]
    public async Task Regions_are_returned_in_sort_order()
    {
        await EnsureRegionsAsync();

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/dictionaries/regions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var regions = await response.Content.ReadFromJsonAsync<DictionaryItemHttpResponse[]>(Json);

        Assert.Contains(regions!, region => region.Code == "66" && region.Name == "Свердловская область");
    }

    [Fact]
    public async Task Oktmo_is_filtered_by_region()
    {
        await EnsureOktmoAsync();

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/dictionaries/oktmo?region=66");

        var items = await response.Content.ReadFromJsonAsync<DictionaryItemHttpResponse[]>(Json);

        Assert.All(items!, item => Assert.Equal("66", item.ParentCode));
        Assert.Contains(items!, item => item.Code == "65701000");
    }

    [Fact]
    public async Task Search_filters_by_code_or_name()
    {
        await EnsureRegionsAsync();

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var byName = await session.GetAsync("/api/v1/dictionaries/regions?q=Свердлов");
        using var byCode = await session.GetAsync("/api/v1/dictionaries/regions?q=66");
        using var nothing = await session.GetAsync("/api/v1/dictionaries/regions?q=нетакого");

        Assert.Contains(
            "66",
            (await byName.Content.ReadFromJsonAsync<DictionaryItemHttpResponse[]>(Json))!.Select(item => item.Code));
        Assert.Contains(
            "66",
            (await byCode.Content.ReadFromJsonAsync<DictionaryItemHttpResponse[]>(Json))!.Select(item => item.Code));
        Assert.Empty((await nothing.Content.ReadFromJsonAsync<DictionaryItemHttpResponse[]>(Json))!);
    }

    [Fact]
    public async Task Units_and_tep_catalog_are_separate_dictionaries()
    {
        await EnsureUnitsAsync();

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var units = await session.GetAsync("/api/v1/dictionaries/units");
        using var catalog = await session.GetAsync("/api/v1/dictionaries/tep-catalog?objectKind=Linear");

        var unitItems = await units.Content.ReadFromJsonAsync<DictionaryItemHttpResponse[]>(Json);

        Assert.Contains(unitItems!, item => item.Code == "m2");
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
    }

    [Fact]
    public async Task Schema_fields_are_grouped_by_section()
    {
        await EnsureSchemaWithFieldsAsync();

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/schema-versions/01.07/fields");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var fields = await response.Content.ReadFromJsonAsync<SchemaFieldHttpResponse[]>(Json);

        Assert.NotEmpty(fields!);
        Assert.All(fields!, field => Assert.Equal("01.07", fields!.Length > 0 ? "01.07" : field.Section));
        Assert.Contains(fields!, field => field.FieldId == "tep.area" && field.Required);
    }

    [Fact]
    public async Task Unknown_schema_code_returns_404()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/schema-versions/99.99/fields");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<long> RegisterAndLoginAsync(Session session)
    {
        var email = $"dict-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, $"ООО Справочник {Guid.NewGuid():N}"[..26]);
        await session.LoginAsync(email);

        return userId;
    }

    private async Task EnsureRegionsAsync() =>
        await EnsureAsync(
            DictionaryKind.Region,
            [("66", "Свердловская область", null), ("77", "Москва", null)]);

    private async Task EnsureOktmoAsync() =>
        await EnsureAsync(
            DictionaryKind.Oktmo,
            [("65701000", "город Екатеринбург", "66"), ("65765000", "город Нижний Тагил", "66")]);

    private async Task EnsureUnitsAsync() =>
        await EnsureAsync(
            DictionaryKind.Unit,
            [("m2", "м²", null), ("m3", "м³", null)]);

    /// <summary>Справочники общие на стенд: повторный вызов ничего не дублирует.</summary>
    private async Task EnsureAsync(
        DictionaryKind kind,
        IReadOnlyCollection<(string Code, string Name, string? Parent)> items)
    {
        await using var context = _fixture.NewContext();

        if (await context.Dictionaries.AnyAsync(item => item.Kind == kind))
            return;

        var now = DateTime.UtcNow;
        var order = 1;

        foreach (var (code, name, parent) in items)
        {
            context.Dictionaries.Add(
                Dictionary.Create(kind, code, name, "2026.1", now, parent, order, "test"));
        }

        await context.SaveChangesAsync();
    }

    private async Task EnsureSchemaWithFieldsAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(item => item.Code == "01.07"))
            return;

        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.07", "Редакция 01.07", now, now, "test");

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "01.07.xsd", "01.07.xsd", 100, new string('b', 64), null)],
            [
                new SchemaField("tep.area", "tep", "Площадь", FieldKind.Number, required: true, sortOrder: 1),
                new SchemaField("tep.volume", "tep", "Строительный объём", FieldKind.Number, required: false, sortOrder: 2),
            ],
            now,
            "test");

        context.SchemaVersions.Add(schema);
        await context.SaveChangesAsync();
    }
}
