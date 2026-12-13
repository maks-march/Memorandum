using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Dictionaries;
using Memorandum.Domain.Dictionaries;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт единого каталога словарей: общие справочники, словари домена
/// и значения, которые приносит версия схемы.
/// </summary>
public sealed class DictionaryCatalogApiTests : IClassFixture<ApiFixture>
{
    private const string SchemaCode = "01.31";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public DictionaryCatalogApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Catalog_requires_authentication()
    {
        using var response = await Client.GetAsync("/api/v1/dictionaries");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Catalog_lists_service_domain_and_schema_dictionaries()
    {
        await SeedReferencesAsync();

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/dictionaries");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var catalog = await response.Content.ReadFromJsonAsync<DictionaryCatalogItemHttpResponse[]>(Json);

        // Справочники сервиса и домена есть всегда: они не зависят от версии схемы.
        Assert.Contains(catalog!, item => item.Code == "regions" && item.Source == "service");
        Assert.Contains(catalog!, item => item.Code == "work-types" && item.Source == "domain" && item.ItemsCount == 4);

        // Значения XSD приходят из комплекта схемы.
        var land = Assert.Single(catalog!, item => item.Code == "land-categories");

        Assert.Equal("xsd", land.Source);
        Assert.Equal("Категории земель", land.Name);
        Assert.Equal(2, land.ItemsCount);
    }

    [Fact]
    public async Task Schema_dictionary_values_come_with_etag()
    {
        await SeedReferencesAsync();

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync($"/api/v1/dictionaries/land-categories?schemaCode={SchemaCode}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("ETag"));

        var values = await response.Content.ReadFromJsonAsync<DictionaryValueHttpResponse[]>(Json);

        Assert.Equal(["земли-поселений", "земли-сельхоз"], values!.Select(value => value.Code));
        Assert.Equal("Земли населённых пунктов", values![0].Name);
        Assert.Equal(1, values[0].SortOrder);

        // Повторный запрос с тем же хешем не отдаёт тело: список не менялся.
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/dictionaries/land-categories?schemaCode={SchemaCode}");
        request.Headers.TryAddWithoutValidation("If-None-Match", response.Headers.ETag!.Tag);

        using var second = await session.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Domain_dictionary_values_are_translated()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/dictionaries/work-types");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var values = await response.Content.ReadFromJsonAsync<DictionaryValueHttpResponse[]>(Json);

        Assert.Equal(4, values!.Length);
        Assert.Equal("Строительство", values[0].Name);
        Assert.Equal("Снос", values[3].Name);
    }

    [Fact]
    public async Task Unknown_dictionary_returns_404()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/dictionaries/no-such-dictionary");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Upload_fills_dictionaries_from_xsd()
    {
        // Версия схемы уникальна на прогон: опубликованный комплект не перезаписывается,
        // а база стенда живёт между прогонами.
        var code = $"01.32-{Guid.NewGuid():N}"[..12];

        var session = await Session.StartAsync(Client);
        var email = $"dict-admin-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Словари");
        await session.LoginAsync(email);

        await using (var context = _fixture.NewContext())
        {
            var user = await context.Users.SingleAsync(item => item.Id == userId);
            user.SetServiceAdmin(true, DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        using var form = new MultipartFormDataContent
        {
            { new StringContent(code), "code" },
            { new StringContent("Редакция 01.32"), "title" },
            { new StringContent("true"), "isActive" },
        };

        var file = new ByteArrayContent(EnumerationPackage());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip");
        form.Add(file, "zip", "package.zip");

        using var upload = await session.PostAsync("/api/v1/admin/schema-versions", (HttpContent)form);

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);

        // Манифест назвал справочник land-categories, XSD объявил перечисление:
        // значения попали в справочник схемы, хотя код словаря в XSD не указан.
        using var values = await session.GetAsync($"/api/v1/dictionaries/land-categories?schemaCode={code}");

        Assert.Equal(HttpStatusCode.OK, values.StatusCode);

        var items = await values.Content.ReadFromJsonAsync<DictionaryValueHttpResponse[]>(Json);

        Assert.Equal(["земли-поселений"], items!.Select(item => item.Code));
        Assert.Equal("земли населённых пунктов", items![0].Name);
    }

    private static async Task<long> RegisterAndLoginAsync(Session session)
    {
        var email = $"dict-catalog-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, $"ООО Каталог {Guid.NewGuid():N}"[..26]);
        await session.LoginAsync(email);

        return userId;
    }

    /// <summary>
    /// Значения справочника схемы: в рабочем сервисе их пишет компиляция комплекта,
    /// тест заводит их напрямую — проверяется контракт выдачи, а не разбор XSD.
    /// </summary>
    private async Task SeedReferencesAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.Dictionaries.AnyAsync(item => item.ReferenceCode == "land-categories"))
            return;

        var now = DateTime.UtcNow;

        var values = new[]
        {
            ("земли-сельхоз", "Земли сельскохозяйственного назначения", 2),
            ("земли-поселений", "Земли населённых пунктов", 1),
        };

        foreach (var (code, name, order) in values)
        {
            var item = Dictionary.Create(
                DictionaryKind.Reference,
                code,
                name,
                SchemaCode,
                now,
                sortOrder: order,
                createdBy: "test");

            item.SetReference("land-categories", now, "test");
            context.Dictionaries.Add(item);
        }

        await context.SaveChangesAsync();
    }

    /// <summary>Комплект с перечислением: XSD объявляет справочник, манифест его использует.</summary>
    private static byte[] EnumerationPackage()
    {
        const string rootXsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                       targetNamespace="urn:memorandum:note:01.32"
                       elementFormDefault="qualified">
              <xs:simpleType name="КатегорииЗемель">
                <xs:restriction base="xs:string">
                  <xs:enumeration value="земли-поселений">
                    <xs:annotation><xs:documentation>земли населённых пунктов</xs:documentation></xs:annotation>
                  </xs:enumeration>
                </xs:restriction>
              </xs:simpleType>
              <xs:element name="Документ" type="xs:string" />
            </xs:schema>
            """;

        const string manifest = """
            [
              { "fieldId": "object.landCategories", "section": "object", "label": "Категории земель",
                "kind": "Reference", "dictionary": "land-categories" }
            ]
            """;

        using var content = new MemoryStream();

        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "main.xsd", rootXsd);
            Write(zip, "manifest.json", manifest);
        }

        return content.ToArray();
    }

    private static void Write(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
