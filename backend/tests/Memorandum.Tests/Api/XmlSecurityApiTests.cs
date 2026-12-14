using Memorandum.Domain.Documents;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;
using Memorandum.Tests.Infrastructure.Api;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Memorandum.Tests.Api;

/// <summary>
/// Безопасность разбора чужого XML и комплекта схемы: XXE, «billion laughs»,
/// внешние ссылки, небезопасные пути архива.
/// </summary>
public sealed class XmlSecurityApiTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string Namespace = "urn:memorandum:note:01.20";

    [Fact]
    public async Task External_entity_is_rejected_and_file_is_not_read()
    {
        using var factory = new MemorandumApiFactory();
        var (session, projectId) = await SetupAsync(factory);

        // Классический XXE: сущность ссылается на файл сервера.
        var xxe = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE Документ [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <Документ xmlns="urn:memorandum:note:01.20">
              <ТЭП><Площадь>&xxe;</Площадь></ТЭП>
            </Документ>
            """;

        using var response = await ImportAsync(session, projectId, xxe);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("INVALID_XML", await response.Content.ReadAsStringAsync());

        await using var context = factory.NewContext();
        Assert.Equal(0, await context.Documents.CountAsync(item => item.ProjectId == projectId));
    }

    [Fact]
    public async Task Billion_laughs_is_rejected_without_growing_content()
    {
        using var factory = new MemorandumApiFactory();
        var (session, projectId) = await SetupAsync(factory);

        // «Billion laughs»: сущности размножают друг друга. DOCTYPE запрещён,
        // поэтому разбор отказывает до развёртывания сущностей.
        var laughs = """
            <?xml version="1.0"?>
            <!DOCTYPE lolz [
              <!ENTITY lol "lol">
              <!ENTITY lol1 "&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;">
              <!ENTITY lol2 "&lol1;&lol1;&lol1;&lol1;&lol1;&lol1;&lol1;&lol1;&lol1;&lol1;">
              <!ENTITY lol3 "&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;">
            ]>
            <Документ xmlns="urn:memorandum:note:01.20">&lol3;</Документ>
            """;

        using var response = await ImportAsync(session, projectId, laughs);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("INVALID_XML", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Schema_location_in_imported_file_is_ignored()
    {
        using var factory = new MemorandumApiFactory();
        var (session, projectId) = await SetupAsync(factory);

        // Ссылка на внешнюю схему в самом файле: она не должна подгружаться.
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <Документ xmlns="urn:memorandum:note:01.20"
                      xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                      xsi:schemaLocation="urn:memorandum:note:01.20 https://example.invalid/schema.xsd">
              <ТЭП><Площадь>1200,5</Площадь></ТЭП>
            </Документ>
            """;

        using var response = await ImportAsync(session, projectId, xml);

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Импорт не прошёл: {raw}");

        var result = JsonSerializer.Deserialize<DocumentImportResultHttpResponse>(raw, Json)!;

        // Атрибут схемы не помешал переносу: значение взято по пути каталога.
        Assert.Equal("01.20", result.DetectedSchemaCode);
        Assert.Equal(1, result.ImportedFields);
        Assert.Empty(result.Warnings);

        // Значение перенесено по пути каталога, атрибут схемы ни на что не повлиял.
        await using var context = factory.NewContext();
        var document = await context.Documents.SingleAsync(item => item.Id == result.DocumentId);

        // Число приведено к JSON-числу: «1200,5» в XML — это 1200.5 в содержимом.
        Assert.Contains("1200.5", document.DataJson);
    }

    [Fact]
    public async Task Non_xml_file_is_rejected_as_invalid_xml()
    {
        using var factory = new MemorandumApiFactory();
        var (session, projectId) = await SetupAsync(factory);

        using var form = Form(Encoding.UTF8.GetBytes("это не xml, а обычный текст"));
        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents/import",
            (HttpContent)form);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("INVALID_XML", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Too_big_import_is_rejected_with_413()
    {
        using var factory = new MemorandumApiFactory();
        var (session, projectId) = await SetupAsync(factory);

        var big = new byte[Memorandum.Application.Documents.DocumentImportService.MaxFileBytes + 1024];
        using var form = Form(big);
        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents/import",
            (HttpContent)form);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData("../evil.xsd")]
    [InlineData("/abs/evil.xsd")]
    [InlineData("nested.zip")]
    public async Task Unsafe_archive_paths_are_rejected(string path)
    {
        using var factory = new MemorandumApiFactory();

        var session = await Session.StartAsync(factory.CreateClient());
        var email = $"zip-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Архив");
        await session.LoginAsync(email);

        await using (var context = factory.NewContext())
        {
            var user = await context.Users.SingleAsync(item => item.Id == userId);
            user.SetServiceAdmin(true, DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        using var response = await UploadAsync(session, $"01.{Guid.NewGuid():N}"[..12], path);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("ZIP_UNSAFE_PATH", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Schema_with_external_include_is_not_resolved()
    {
        using var factory = new MemorandumApiFactory();

        var session = await Session.StartAsync(factory.CreateClient());
        var email = $"xsd-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Схемы");
        await session.LoginAsync(email);

        await using (var context = factory.NewContext())
        {
            var user = await context.Users.SingleAsync(item => item.Id == userId);
            user.SetServiceAdmin(true, DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        // Схема ссылается на файл вне комплекта: он не должен подгружаться с диска.
        var external = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                       targetNamespace="urn:memorandum:note:external"
                       elementFormDefault="qualified">
              <xs:include schemaLocation="file:///etc/passwd" />
              <xs:element name="Документ" type="xs:string" />
            </xs:schema>
            """;

        using var response = await UploadAsync(
            session,
            $"01.{Guid.NewGuid():N}"[..12],
            path: null,
            rootXsd: external);

        // Внешний include не читается: схема собирается без файла с диска, показать
        // его содержимое через каталог невозможно — в каталоге только свои элементы.
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.UnprocessableEntity, raw);

        if (response.StatusCode == HttpStatusCode.Created)
        {
            var code = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!.Code;

            using var catalog = await session.GetAsync($"/api/v1/admin/schema-versions/{code}/catalog");
            var catalogRaw = await catalog.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
            Assert.DoesNotContain("/etc/passwd", catalogRaw);
        }
        else
        {
            Assert.Contains("SCHEMA_", raw);
        }
    }

    private static async Task<(Session Session, long ProjectId)> SetupAsync(MemorandumApiFactory factory)
    {
        // Клиент запускает приложение: до этого строка подключения стенда ещё не собрана.
        var session = await Session.StartAsync(factory.CreateClient());
        await EnsureSchemaAsync(factory);

        var email = $"import-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Импорт");
        await session.LoginAsync(email);

        using var project = await session.PostAsync(
            "/api/v1/projects",
            new CreateProjectHttpRequest(
                $"Импорт {Guid.NewGuid():N}"[..20],
                "Многоквартирный жилой дом",
                "Construction",
                "NonIndustrial",
                AddressText: "г. Екатеринбург, ул. Ленина, 15"));

        var raw = await project.Content.ReadAsStringAsync();
        Assert.True(project.StatusCode == HttpStatusCode.Created, $"Проект не создан: {raw}");

        return (session, JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(raw, Json)!.Project.Id);
    }

    private static MultipartFormDataContent Form(byte[] content, string fileName = "note.xml")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        form.Add(file, "file", fileName);

        return form;
    }

    private static Task<HttpResponseMessage> ImportAsync(Session session, long projectId, string xml) =>
        session.PostAsync(
            $"/api/v1/projects/{projectId}/documents/import",
            (HttpContent)Form(Encoding.UTF8.GetBytes(xml)));

    /// <summary>Версия схемы с пространством имён импорта и путём в XML.</summary>
    private static async Task EnsureSchemaAsync(MemorandumApiFactory factory)
    {
        // Импорт распознаёт редакцию по пространству имён корня, а поле — по пути в XML.
        var fields = new[]
        {
            SchemaField.Define(
                "tep.area", "tep", "Площадь", FieldKind.Number,
                required: false, sortOrder: 1, xmlPath: "/Документ/ТЭП/Площадь"),
        };

        await using var context = factory.NewContext();

        if (await context.SchemaVersions.AnyAsync(item => item.Code == "01.20"))
            return;

        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, "01.20", "Редакция 01.20", now, now, "test");

        // Компиляция фиксирует пространство имён: по нему импорт распознаёт редакцию файла.
        schema.MarkCompiled("01.20.xsd", Namespace, fields, now, "test", new string('b', 64));

        context.SchemaVersions.Add(schema);
        await context.SaveChangesAsync();
    }

    /// <summary>Архив комплекта с одним небезопасным путём или с внешним include.</summary>
    private static Task<HttpResponseMessage> UploadAsync(
        Session session,
        string code,
        string? path,
        string? rootXsd = null)
    {
        using var content = new MemoryStream();

        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(
                zip,
                "main.xsd",
                rootXsd ?? $"""
                    <?xml version="1.0" encoding="utf-8"?>
                    <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                               targetNamespace="{Namespace}"
                               elementFormDefault="qualified">
                      <xs:element name="Документ" type="xs:string" />
                    </xs:schema>
                    """);

            Write(zip, "manifest.json", $$"""{ "schemaCode": "{{code}}", "fields": [ { "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Number", "required": false } ] }""");

            if (path is "nested.zip")
            {
                // Вложенный архив: ещё один zip внутри комплекта.
                var nested = zip.CreateEntry(path);
                using var inner = new MemoryStream();
                using (var innerZip = new ZipArchive(inner, ZipArchiveMode.Create, leaveOpen: true))
                    Write(innerZip, "x.xsd", "<x/>");

                inner.Position = 0;
                inner.CopyTo(nested.Open());
            }
            else if (path is not null)
            {
                Write(zip, path, "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" />");
            }
        }

        var form = new MultipartFormDataContent
        {
            { new StringContent(code), "code" },
            { new StringContent($"Редакция {code}"), "title" },
            { new StringContent("true"), "isActive" },
        };

        var file = new ByteArrayContent(content.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        form.Add(file, "zip", "package.zip");

        return session.PostAsync("/api/v1/admin/schema-versions", (HttpContent)form);
    }

    private static void Write(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
