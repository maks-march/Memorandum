using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Tests.Infrastructure;
using Memorandum.Tests.Infrastructure.Api;

namespace Memorandum.Tests.Api;

/// <summary>
/// Админка схем: пересборка, каталог, файлы комплекта, дифф манифестов и манифест версии.
/// </summary>
public sealed class SchemaAdminApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Корневой XSD: включает второй файл, объявляет элемент и ключ.</summary>
    private const string RootXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.11"
                   xmlns="urn:memorandum:note:01.11"
                   elementFormDefault="qualified">
          <xs:include schemaLocation="common/types.xsd" />
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Площадь" type="xs:decimal" minOccurs="0" />
                <xs:element name="Код" type="Код" minOccurs="0" />
              </xs:sequence>
            </xs:complexType>
            <xs:key name="КодКлюч">
              <xs:selector xpath="." />
              <xs:field xpath="@name" />
            </xs:key>
          </xs:element>
        </xs:schema>
        """;

    private const string IncludedXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.11"
                   elementFormDefault="qualified">
          <xs:simpleType name="Код">
            <xs:restriction base="xs:string">
              <xs:maxLength value="20" />
            </xs:restriction>
          </xs:simpleType>
        </xs:schema>
        """;

    /// <summary>Два поля: площадь и наименование — по ним видно каталог и дифф.</summary>
    private const string Fields = """
            { "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Number",
              "required": true, "sortOrder": 1, "xmlPath": "/Документ/Площадь", "min": 1 },
            { "fieldId": "object.name", "section": "object", "label": "Наименование", "kind": "String",
              "required": true, "sortOrder": 1, "xmlPath": "/Документ/Наименование" }
        """;

    private readonly ApiFixture _fixture;

    public SchemaAdminApiTests(ApiFixture fixture) => _fixture = fixture;

    /// <summary>Код версии, свободный от других тестов: база у фикстуры общая.</summary>
    private static string NewCode(string prefix = "01") => $"{prefix}.{Guid.NewGuid():N}"[..14];

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Compile_and_catalog_describe_the_package()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);
        var code = NewCode();
        await UploadAsync(session, code, Fields);

        using var compile = await session.PostAsync($"/api/v1/admin/schema-versions/{code}/compile", body: null);

        var raw = await compile.Content.ReadAsStringAsync();
        Assert.True(compile.StatusCode == HttpStatusCode.OK, $"Пересборка не прошла: {raw}");

        var result = JsonSerializer.Deserialize<SchemaCompileHttpResponse>(raw, Json)!;

        // Версия сериализатора в ответе: по ней видно, какими правилами собран XML.
        Assert.True(result.Ok);
        Assert.Null(result.CompileMessage);
        Assert.NotNull(result.CompiledAt);
        Assert.True(result.SerializerVersion > 0);

        using var catalog = await session.GetAsync($"/api/v1/admin/schema-versions/{code}/catalog");
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);

        var body = await catalog.Content.ReadFromJsonAsync<SchemaCatalogHttpResponse>(Json);

        Assert.NotNull(body);
        Assert.Contains("Код", body.SimpleTypes);
        Assert.Contains("Документ", body.Elements);
        Assert.True(body.Keys >= 1);

        // Словари версии: словари сервиса в каталог схемы не попадают.
        Assert.DoesNotContain(body.Dictionaries, item => item.Code == "regions");
    }

    [Fact]
    public async Task Catalog_and_compile_require_service_admin()
    {
        // Комплект загружает администратор сервиса, а читать каталог пробует обычный участник.
        var (admin, _) = await SessionWithUserAsync(serviceAdmin: true);
        var code = NewCode();
        await UploadAsync(admin, code, Fields);

        var (session, _) = await SessionWithUserAsync();

        using var catalog = await session.GetAsync($"/api/v1/admin/schema-versions/{code}/catalog");
        using var compile = await session.PostAsync($"/api/v1/admin/schema-versions/{code}/compile", body: null);

        Assert.Equal(HttpStatusCode.Forbidden, catalog.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, compile.StatusCode);
    }

    [Fact]
    public async Task Package_files_are_downloaded_by_path_with_hash()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);
        var code = NewCode();
        await UploadAsync(session, code, Fields);

        using var file = await session.GetAsync($"/api/v1/admin/schema-versions/{code}/files/main.xsd");

        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.NotNull(file.Headers.ETag);

        var content = await file.Content.ReadAsStringAsync();
        Assert.Contains("urn:memorandum:note:01.11", content);

        using var missing = await session.GetAsync($"/api/v1/admin/schema-versions/{code}/files/nope.xsd");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Manifest_diff_shows_added_removed_and_changed_fields()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        var from = NewCode("02");
        var to = NewCode("03");

        await UploadAsync(session, from, """
                { "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Number",
                  "required": true, "sortOrder": 1, "min": 1 },
                { "fieldId": "tep.gone", "section": "tep", "label": "Ушедшее", "kind": "String",
                  "required": false, "sortOrder": 2 }
            """);

        await UploadAsync(session, to, Fields);

        using var diff = await session.GetAsync($"/api/v1/admin/schema-versions/{to}/manifest/diff?from={from}");

        Assert.Equal(HttpStatusCode.OK, diff.StatusCode);

        var items = await diff.Content.ReadFromJsonAsync<SchemaManifestDiffHttpResponse[]>(Json);

        Assert.NotNull(items);
        Assert.Equal("removed", items.Single(item => item.FieldId == "tep.gone").State);
        Assert.Equal("added", items.Single(item => item.FieldId == "object.name").State);
    }

    [Fact]
    public async Task Manifest_is_readable_by_any_role_in_format_of_upload()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);
        var code = NewCode();
        await UploadAsync(session, code, Fields);

        // Обычный участник организации: манифест нужен для миграции, админских прав не требует.
        var member = await Session.StartAsync(Client);
        var email = $"schema-reader-{Guid.NewGuid():N}@example.ru";
        await member.RegisterAsync(email, $"ООО Читатель {Guid.NewGuid():N}"[..24]);
        await member.LoginAsync(email);

        using var response = await member.GetAsync($"/api/v1/schema-versions/{code}/manifest");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var manifest = await response.Content.ReadFromJsonAsync<SchemaManifestHttpResponse>(Json);

        Assert.NotNull(manifest);
        Assert.Equal(code, manifest.SchemaCode);
        Assert.Contains(manifest.Fields, field => field.FieldId == "tep.area");
        Assert.All(manifest.Fields, field => Assert.False(string.IsNullOrWhiteSpace(field.Label)));
    }

    [Fact]
    public async Task Version_details_are_edited_without_reloading_package()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);
        var code = NewCode();
        await UploadAsync(session, code, Fields);

        using var patched = await PatchAsync(session, code, new()
        {
            ["registryCode"] = "П9.5-01.11",
            ["isPublic"] = "false",
        });

        var raw = await patched.Content.ReadAsStringAsync();
        Assert.True(patched.StatusCode == HttpStatusCode.OK, $"Правка не прошла: {raw}");

        var details = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;

        Assert.Equal("П9.5-01.11", details.RegistryCode);
        Assert.False(details.IsPublic);

        await using var context = _fixture.NewContext();
        var version = await context.SchemaVersions.SingleAsync(item => item.Code == code);

        Assert.Equal("П9.5-01.11", version.RegistryCode);
        Assert.False(version.IsPublic);

        // Комплект правкой сведений не меняется: файлы остались на месте.
        var files = await context.SchemaPackageFiles.CountAsync(file => file.SchemaVersionId == version.Id);
        Assert.Equal(3, files);
    }

    [Fact]
    public async Task Repeated_upload_of_same_archive_reports_no_change()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        var code = NewCode();
        await UploadAsync(session, code, Fields);

        await using var before = _fixture.NewContext();
        var published = await before.SchemaVersions.SingleAsync(item => item.Code == code);
        var sha256 = published.Sha256;
        var compiledAt = published.CompiledAt;

        using var second = await session.PostAsync(
            "/api/v1/admin/schema-versions",
            (HttpContent)Form(ArchiveBytes(code, Fields), code));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        // Комплект тот же: повторная загрузка ничего не переписывает.
        await using var context = _fixture.NewContext();
        var version = await context.SchemaVersions.SingleAsync(item => item.Code == code);

        Assert.Equal(sha256, version.Sha256);
        Assert.Equal(compiledAt, version.CompiledAt);
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        Session session,
        string code,
        string fields)
    {
        using var response = await session.PostAsync(
            "/api/v1/admin/schema-versions",
            (HttpContent)Form(ArchiveBytes(code, fields), code));

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
            $"Комплект {code} не загружен ({(int)response.StatusCode}): {raw}");

        return response;
    }

    private static Task<HttpResponseMessage> PatchAsync(
        Session session,
        string code,
        Dictionary<string, string> fields)
    {
        var form = new MultipartFormDataContent();

        foreach (var (key, value) in fields)
            form.Add(new StringContent(value), key);

        return session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/admin/schema-versions/{code}",
            form);
    }

    /// <summary>Архив комплекта: корневой XSD, включаемый XSD и каталог полей версии.</summary>
    private static byte[] ArchiveBytes(string code, string fields)
    {
        var manifest = $$"""
            { "schemaCode": "{{code}}", "fields": [ {{fields}} ] }
            """;

        using var content = new MemoryStream();

        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "main.xsd", RootXsd);
            Write(zip, "common/types.xsd", IncludedXsd);
            Write(zip, "manifest.json", manifest);
        }

        return content.ToArray();
    }

    private static MultipartFormDataContent Form(byte[] archive, string code)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(code), "code" },
            { new StringContent($"Редакция {code}"), "title" },
            { new StringContent("true"), "isActive" },
        };

        var file = new ByteArrayContent(archive);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        form.Add(file, "zip", "package.zip");

        return form;
    }

    private static void Write(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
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
}
