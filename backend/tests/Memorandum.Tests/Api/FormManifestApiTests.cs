using Memorandum.Domain.Documents;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>HTTP-контракт манифеста формы: каталог полей и версия комплекта для кеша.</summary>
public sealed class FormManifestApiTests : IClassFixture<ApiFixture>
{
    private const string Code = "01.21";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public FormManifestApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Manifest_requires_authentication()
    {
        using var response = await Client.GetAsync($"/api/v1/schema-versions/{Code}/form-manifest");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Manifest_returns_fields_with_format_hint_and_group()
    {
        await PrepareTestDataAsync();
        var session = await SignInAsync();

        using var response = await session.GetAsync($"/api/v1/schema-versions/{Code}/form-manifest");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var manifest = await response.Content.ReadFromJsonAsync<FormManifestHttpResponse>(Json);

        Assert.Equal(Code, manifest!.SchemaCode);
        // Версия комплекта — хеш файлов схемы: по нему клиент понимает, что форма устарела.
        Assert.Equal(new string('a', 64), manifest.Version);

        // Порядок вывода: раздел, затем порядок поля в разделе.
        Assert.Equal(
            ["object.name", "object.oktmo", "tep.area"],
            manifest.Fields.Select(field => field.FieldId));

        var oktmo = manifest.Fields[1];

        Assert.Equal("Reference", oktmo.Kind);
        Assert.Equal("oktmo", oktmo.Dictionary);
        Assert.Equal("digits", oktmo.Format);
        Assert.Equal("8 или 11 цифр", oktmo.Hint);
        Assert.Equal("Сведения об объекте", oktmo.Group);
        Assert.True(oktmo.Required);
        Assert.Equal("/Документ/Объект/ОКТМО", oktmo.XmlPath);
    }

    [Fact]
    public async Task Manifest_returns_etag_with_package_hash()
    {
        await PrepareTestDataAsync();
        var session = await SignInAsync();

        using var response = await session.GetAsync($"/api/v1/schema-versions/{Code}/form-manifest");

        Assert.True(response.Headers.TryGetValues("ETag", out var values));
        Assert.Equal($"\"{new string('a', 64)}\"", Assert.Single(values!));
    }

    [Fact]
    public async Task Manifest_groups_fields_by_section_in_document_order()
    {
        await PrepareTestDataAsync();
        var session = await SignInAsync();

        using var response = await session.GetAsync($"/api/v1/schema-versions/{Code}/form-manifest");
        var manifest = await response.Content.ReadFromJsonAsync<FormManifestHttpResponse>(Json);

        Assert.Equal(10, manifest!.Sections.Count);
        Assert.Equal("object", manifest.Sections[0].Code);
        Assert.Equal(1, manifest.Sections[0].Order);
        Assert.Equal(["object.name", "object.oktmo"], manifest.Sections[0].Fields.Select(field => field.FieldId));

        var tep = manifest.Sections.Single(section => section.Code == "tep");

        Assert.Equal("Технико-экономические показатели", tep.Title);
        Assert.Single(tep.Fields);
        Assert.Equal(3, manifest.Fields.Count);
    }

    [Fact]
    public async Task Manifest_answers_304_for_matching_etag()
    {
        await PrepareTestDataAsync();
        var session = await SignInAsync();

        using var first = await session.GetAsync($"/api/v1/schema-versions/{Code}/form-manifest");
        var etag = first.Headers.ETag!.Tag;

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/schema-versions/{Code}/form-manifest");
        request.Headers.TryAddWithoutValidation("If-None-Match", etag);

        using var second = await session.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unknown_schema_returns_404()
    {
        var session = await SignInAsync();

        using var response = await session.GetAsync("/api/v1/schema-versions/99.99/form-manifest");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Fields_endpoint_returns_the_same_catalog()
    {
        await PrepareTestDataAsync();
        var session = await SignInAsync();

        using var manifestResponse = await session.GetAsync($"/api/v1/schema-versions/{Code}/form-manifest");
        using var fieldsResponse = await session.GetAsync($"/api/v1/schema-versions/{Code}/fields");

        var manifest = await manifestResponse.Content.ReadFromJsonAsync<FormManifestHttpResponse>(Json);
        var fields = await fieldsResponse.Content.ReadFromJsonAsync<SchemaFieldHttpResponse[]>(Json);

        Assert.Equal(manifest!.Fields.Count, fields!.Length);
        Assert.Equal(
            manifest.Fields.Select(field => field.FieldId),
            fields.Select(field => field.FieldId));
    }

    private async Task<Session> SignInAsync()
    {
        var session = await Session.StartAsync(Client);
        var email = $"manifest-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Манифест");
        await session.LoginAsync(email);

        return session;
    }

    /// <summary>Версия с тремя полями: два в разделе объекта и одно в ТЭП.</summary>
    private async Task PrepareTestDataAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(version => version.Code == Code))
            return;

        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, Code, "Редакция 01.21", now, now, "test");

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "main.xsd", "main.xsd", 100, new string('b', 64), null)],
            [
                SchemaField.Define("tep.area", "tep", "Площадь", FieldKind.Number, required: true, sortOrder: 1),
                SchemaField.Define("object.name", "object", "Наименование", FieldKind.String, required: true, sortOrder: 1),
                SchemaField.Define(
                    "object.oktmo",
                    "object",
                    "Код ОКТМО",
                    FieldKind.Reference,
                    required: true,
                    sortOrder: 2,
                    dictionary: "oktmo",
                    format: "digits",
                    hint: "8 или 11 цифр",
                    group: "Сведения об объекте",
                    xmlPath: "/Документ/Объект/ОКТМО"),
            ],
            now,
            "test");

        context.SchemaVersions.Add(schema);
        await context.SaveChangesAsync();
    }
}
