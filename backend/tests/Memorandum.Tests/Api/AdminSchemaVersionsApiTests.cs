using Memorandum.Domain.Documents;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Domain.Schemas;
using Memorandum.Domain.Users;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>HTTP-контракт загрузки комплекта схемы: архив, компиляция, каталог полей.</summary>
public sealed class AdminSchemaVersionsApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string RootXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.08"
                   xmlns="urn:memorandum:note:01.08"
                   elementFormDefault="qualified">
          <xs:include schemaLocation="common/types.xsd" />
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Площадь" type="xs:decimal" minOccurs="0" />
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private const string IncludedXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.08"
                   elementFormDefault="qualified">
          <xs:simpleType name="Код">
            <xs:restriction base="xs:string">
              <xs:maxLength value="20" />
            </xs:restriction>
          </xs:simpleType>
        </xs:schema>
        """;

    private const string Manifest = """
        [
          { "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Number", "required": true, "sortOrder": 1 },
          { "fieldId": "object.name", "section": "object", "label": "Наименование", "kind": "String", "required": true, "sortOrder": 1 }
        ]
        """;

    private readonly ApiFixture _fixture;

    public AdminSchemaVersionsApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Upload_requires_service_admin()
    {
        var (session, _) = await SessionWithUserAsync();

        using var response = await UploadAsync(session, Package(), "01.08", "Редакция 01.08");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Upload_requires_antiforgery_token()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, Package(), "01.08", "Редакция 01.08", withToken: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_compiles_package_and_publishes_field_catalog()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, Package(), "01.09", "Редакция 01.09");

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Загрузка не прошла ({(int)response.StatusCode}): {raw}");

        var version = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;

        Assert.Equal("01.09", version.Code);
        Assert.Equal("main.xsd", version.EntryPoint);
        Assert.Equal("urn:memorandum:note:01.08", version.TargetNamespace);
        Assert.Null(version.CompileMessage);
        Assert.NotNull(version.CompiledAt);
        Assert.NotNull(version.PublishedAt);
        Assert.Equal(64, version.Sha256!.Length);
        Assert.Equal(2, version.FieldCount);
        Assert.Equal(3, version.Files.Count);
        Assert.Contains(version.Files, file => file.Path == "common/types.xsd");
        Assert.Contains(version.Files, file => file.Path == "manifest.json");

        // Каталог и корневой XSD сохранились в базе.
        await using var context = _fixture.NewContext();
        var stored = await context.SchemaVersions
            .Include(item => item.Fields)
            .Include(item => item.PackageFiles)
            .SingleAsync(item => item.Code == "01.09");

        Assert.Equal(2, stored.Fields.Count);
        Assert.Equal(3, stored.PackageFiles.Count);
        Assert.True(stored.IsRunnable);
    }

    [Fact]
    public async Task Upload_without_manifest_is_unprocessable()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, Package(withManifest: false), "01.08", "Редакция 01.08");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("manifest.json", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_with_broken_schema_is_unprocessable()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        var broken = Package(rootXsd: RootXsd.Replace("xs:include", "xs:include schemaLocation=\"missing.xsd\" ignored=\"\""));

        using var response = await UploadAsync(session, broken, "01.08", "Редакция 01.08");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Upload_rejects_non_zip_file()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, Encoding.UTF8.GetBytes("not a zip"), "01.08", "Редакция 01.08", fileName: "package.xml");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Upload_without_archive_is_bad_request()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var form = new MultipartFormDataContent
        {
            { new StringContent("01.08"), "code" },
            { new StringContent("Редакция 01.08"), "title" },
        };

        // Явное приведение: иначе выберется перегрузка с JSON-телом.
        using var response = await session.PostAsync("/api/v1/admin/schema-versions", (HttpContent)form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_with_broken_schema_keeps_version_replaceable()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        // Неудачная компиляция фиксируется в версии: комплект ещё не рабочий,
        // значит его можно заменить, не заводя новую версию.
        using var broken = await UploadAsync(session, Package(withManifest: false), "01.12", "Редакция 01.12", isActive: false);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, broken.StatusCode);

        using var fixedPackage = await UploadAsync(session, Package(), "01.12", "Редакция 01.12", isActive: false);

        Assert.Equal(HttpStatusCode.Created, fixedPackage.StatusCode);

        await using var context = _fixture.NewContext();
        var version = await context.SchemaVersions.SingleAsync(item => item.Code == "01.12");

        Assert.NotNull(version.CompiledAt);
        Assert.Null(version.CompileMessage);
    }

    [Fact]
    public async Task Upload_fills_package_of_unpublished_version()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        // Версия заведена заранее без комплекта: так выглядит редакция, к которой
        // комплект подгружают позже. Пока она не скомпилирована, её можно наполнить.
        await SeedEmptyVersionAsync("01.10", "Редакция 01.10");

        using var response = await UploadAsync(session, Package(), "01.10", "Редакция 01.10 (комплект)");

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Загрузка не прошла ({(int)response.StatusCode}): {raw}");

        var version = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;

        Assert.Equal("Редакция 01.10 (комплект)", version.Title);
        Assert.Equal(3, version.Files.Count);
        Assert.Equal(2, version.FieldCount);
        Assert.Equal(3, await CountPackagesAsync());
    }

    [Fact]
    public async Task Published_version_is_not_replaced_by_another_package()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var first = await UploadAsync(session, Package(), "01.11", "Редакция 01.11");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // Другой комплект под тем же кодом: опубликованная версия неизменяема.
        var other = Package(rootXsd: RootXsd.Replace("name=\"Площадь\"", "name=\"Площадь2\"", StringComparison.Ordinal));
        using var second = await UploadAsync(session, other, "01.11", "Редакция 01.11 (правка)");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("SCHEMA_IMMUTABLE", await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_of_same_archive_reports_no_change()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var first = await UploadAsync(session, Package(), "01.13", "Редакция 01.13");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var before = _fixture.NewContext();
        var published = await before.SchemaVersions.SingleAsync(item => item.Code == "01.13");
        var compiledAt = published.CompiledAt;

        // Тот же архив: комплект не переписывается, ответ — 200 с прежней версией.
        using var second = await UploadAsync(session, Package(), "01.13", "Редакция 01.13");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        await using var after = _fixture.NewContext();
        var version = await after.SchemaVersions.SingleAsync(item => item.Code == "01.13");

        Assert.Equal(compiledAt, version.CompiledAt);
        Assert.Equal(3, await after.SchemaPackageFiles.CountAsync(file => file.SchemaVersion!.Code == "01.13"));
    }

    [Fact]
    public async Task Upload_validates_metadata()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, Package(), code: "01 08", title: "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadAsStringAsync();

        Assert.Contains("code", problem);
        Assert.Contains("title", problem);
    }

    /// <summary>Версия без комплекта: состояние «редакция заведена, архив ещё не загружен».</summary>
    private async Task SeedEmptyVersionAsync(string code, string title)
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(version => version.Code == code))
            return;

        context.SchemaVersions.Add(
            SchemaVersion.Register(DocumentKinds.Default, code, title, DateTime.UtcNow, DateTime.UtcNow, "test"));

        await context.SaveChangesAsync();
    }

    private async Task<int> CountPackagesAsync()
    {
        await using var context = _fixture.NewContext();

        return await context.SchemaPackageFiles.CountAsync(file => file.SchemaVersion!.Code == "01.10");
    }

    /// <summary>Сеанс с вошедшим пользователем; при необходимости — администратор сервиса.</summary>
    private async Task<(Session Session, long UserId)> SessionWithUserAsync(bool serviceAdmin = false)
    {
        var session = await Session.StartAsync(Client);
        var email = $"schema-admin-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Схемы");
        await session.LoginAsync(email);

        if (serviceAdmin)
        {
            await using var context = _fixture.NewContext();
            var user = await context.Users.SingleAsync(item => item.Id == userId);
            user.SetServiceAdmin(true, DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        return (session, userId);
    }

    private Task<HttpResponseMessage> UploadAsync(
        Session session,
        byte[] archive,
        string? code,
        string? title,
        bool withToken = true,
        bool isActive = true,
        string fileName = "package.zip")
    {
        var form = new MultipartFormDataContent();

        if (code is not null)
            form.Add(new StringContent(code), "code");

        if (title is not null)
            form.Add(new StringContent(title), "title");

        form.Add(new StringContent(isActive ? "true" : "false"), "isActive");

        var file = new ByteArrayContent(archive);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        form.Add(file, "zip", fileName);

        if (!withToken)
            session.ClearCsrfToken();

        return session.PostAsync("/api/v1/admin/schema-versions", (HttpContent)form);
    }

    /// <summary>Архив комплекта: корневой XSD, включаемый XSD и каталог полей.</summary>
    private static byte[] Package(bool withManifest = true, string? rootXsd = null)
    {
        using var content = new MemoryStream();

        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "main.xsd", rootXsd ?? RootXsd);
            Write(zip, "common/types.xsd", IncludedXsd);

            if (withManifest)
                Write(zip, "manifest.json", Manifest);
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
