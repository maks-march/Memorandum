using Memorandum.Domain.Documents;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// Контуры проверки: адрес замечания, порядок элементов по схеме, проверка раздела
/// и правила, которые нельзя потерять при загрузке комплекта.
/// </summary>
public sealed class ValidationContoursApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public ValidationContoursApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Check_reports_contour_and_xml_path_for_field_error()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");

        using var response = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);
        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        var error = Assert.Single(check!.Errors.Where(issue => issue.Severity == "Error").ToArray());

        // Фронт делает «Перейти» по контуру и адресу поля, а подсветку — по xmlPath.
        Assert.Equal("fields", error.Contour);
        Assert.Equal("required_missing", error.Code);
        Assert.Equal("tep.area", error.FieldId);
        Assert.Equal("/Документ/ТЭП/Площадь", error.XmlPath);
        Assert.Equal(["fields", "rules"], check.Contours);
    }

    [Fact]
    public async Task Xsd_contour_is_skipped_when_fields_has_errors()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");
        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/validate",
            new ValidateDocumentHttpRequest(["fields", "xsd"]));
        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);
        Assert.Contains(check!.Errors, issue => issue.Contour == "fields" && issue.Code == "required_missing");
        Assert.DoesNotContain(check.Contours, contour => contour == "xsd");
        // [fix(audit-2026-12-26-v2)] Проверяем, что XSD-ошибки действительно не добавлялись при провале fields.
        Assert.DoesNotContain(check.Errors, issue => issue.Contour == "xsd");
    }

    [Fact]
    public async Task Contours_limit_the_check()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");

        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/validate",
            new ValidateDocumentHttpRequest(["rules"]));
        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        // Полевой контур не запускался: ошибка обязательности не найдена,
        // но и XSD не гонялся — контур не запрошен.
        Assert.DoesNotContain(check!.Errors, issue => issue.Contour == "fields");
        Assert.Equal(["rules"], check.Contours);
    }

    [Fact]
    public async Task Unknown_contour_is_bad_request()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");

        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/validate",
            new ValidateDocumentHttpRequest(["fields", "unknown"]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("unknown", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Section_check_answers_by_section_and_keeps_status_draft()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");

        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/sections/object/validate",
            body: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        // Раздел объекта заполнен: своих ошибок нет, XSD не запускался.
        Assert.DoesNotContain(check!.Errors, issue => issue.Severity == "Error");
        Assert.Equal(["fields", "rules"], check.Contours);

        using var card = await session.GetAsync($"/api/v1/documents/{documentId}");
        var details = await card.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);

        // Проверка раздела не подтверждает документ целиком: XML выгружать рано.
        Assert.NotEqual("verified", details!.Document.Status);
        Assert.False(details.CanDownloadXml);
    }

    [Fact]
    public async Task Unknown_section_is_bad_request()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");

        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/sections/unknown/validate",
            body: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Conditional_rule_requires_route_address_for_linear_object()
    {
        var (session, documentId) = await CreateDocumentAsync("Linear");

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"100"}""")));
        filled.EnsureSuccessStatusCode();

        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/validate",
            new ValidateDocumentHttpRequest(["rules"]));
        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        var rule = Assert.Single(check!.Errors.Where(issue => issue.Contour == "rules").ToArray());

        Assert.Equal("conditional_required", rule.Code);
        Assert.Equal("object.address", rule.FieldId);
    }

    [Fact]
    public async Task Xml_order_follows_schema_sequence()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200,5"}""")));
        filled.EnsureSuccessStatusCode();

        // [fix(audit-2026-12-26-v2)] Полная проверка всех 3 контуров (включая rules) обязательна для выгрузки XML.
        using var check = await session.PostAsync(
            $"/api/v1/documents/{documentId}/validate",
            body: null);
        check.EnsureSuccessStatusCode();

        using var saved = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);

        using var file = await session.GetAsync($"/api/v1/documents/{documentId}/xml/download");

        // Порядок «Объект», затем «ТЭП» задаёт xs:sequence, а не порядок каталога.
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);

        var xml = await file.Content.ReadAsStringAsync();

        Assert.True(
            xml.IndexOf("Объект", StringComparison.Ordinal) is var objectIndex
            && objectIndex >= 0
            && objectIndex < xml.IndexOf("ТЭП", StringComparison.Ordinal),
            xml);
    }

    [Fact]
    public void Compiled_schema_is_cached_per_package()
    {
        var schema = Schema();
        var cache = new SchemaSetCache();

        var first = cache.Get(schema);
        var second = cache.Get(schema);

        Assert.NotNull(first);
        Assert.Same(first, second);

        // Схема знает порядок элементов: по нему сборщик выстраивает XML.
        Assert.Equal(0, first!.Position("/Документ", "Объект"));
        Assert.Equal(1, first.Position("/Документ", "ТЭП"));
    }

    [Fact]
    public async Task Required_number_out_of_range_is_reported()
    {
        var (session, documentId) = await CreateDocumentAsync("NonIndustrial");

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"999999999"}""")));
        filled.EnsureSuccessStatusCode();

        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/validate",
            new ValidateDocumentHttpRequest(["fields"]));
        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        Assert.Contains(check!.Errors, issue => issue.Code == "value_out_of_range");
    }

    private static SchemaVersion Schema()
    {
        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.90", "Редакция 01.90", now, now, "test");

        schema.ReplacePackage(
            [
                new SchemaPackageFile(
                    SchemaFileKind.Xsd,
                    "main.xsd",
                    "application/xml",
                    System.Text.Encoding.UTF8.GetBytes(Xsd),
                    now),
            ],
            now);

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "main.xsd", "main.xsd", 100, new string('b', 64), null)],
            [
                SchemaField.Define("object.name", "object", "Наименование", FieldKind.String, false, 1, xmlPath: "/Документ/Объект/Наименование"),
                SchemaField.Define("tep.area", "tep", "Площадь", FieldKind.Number, false, 2, xmlPath: "/Документ/ТЭП/Площадь"),
            ],
            now,
            "test");

        schema.MarkCompiled("main.xsd", "urn:memorandum:note:01.90", schema.Fields.ToArray(), now);

        return schema;
    }

    private async Task<(Session Session, long DocumentId)> CreateDocumentAsync(string objectKind)
    {
        await EnsureSchemaAsync();

        var session = await Session.StartAsync(Client);
        var email = $"contours-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Контуры");
        await session.LoginAsync(email);

        using var project = await session.PostAsync(
            "/api/v1/projects",
            new CreateProjectHttpRequest(
                $"Проект {Guid.NewGuid():N}"[..20],
                "Объект проверки",
                "Construction",
                objectKind,
                AddressText: objectKind == "Linear" ? null : "г. Екатеринбург, ул. Ленина, 15"));

        var raw = await project.Content.ReadAsStringAsync();
        Assert.True(project.IsSuccessStatusCode, raw);

        var projectId = JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(raw, Json)!.Project.Id;

        using var document = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = "Записка", schemaCode = "01.71" });

        var documentRaw = await document.Content.ReadAsStringAsync();
        Assert.True(document.IsSuccessStatusCode, documentRaw);

        var created = JsonSerializer.Deserialize<DocumentHttpResponse>(documentRaw, Json);

        // Раздел объекта заполняем всегда: он нужен проверке правил.
        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{created!.Id}/sections/object",
            JsonContent.Create(new FillSectionHttpRequest(
                $$"""{"name":"Объект проверки","objectKind":"{{objectKind}}","address":"{{(objectKind == "Linear" ? "" : "г. Екатеринбург, ул. Ленина, 15")}}"}""")));
        filled.EnsureSuccessStatusCode();

        return (session, created.Id);
    }

    /// <summary>Схема проверки: два раздела, обязательная площадь с границей диапазона.</summary>
    private async Task EnsureSchemaAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(item => item.Code == "01.71"))
            return;

        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.71", "Редакция 01.71", now, now, "test");

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "01.71.xsd", "01.71.xsd", 100, new string('b', 64), null)],
            [
                SchemaField.Define(
                    "object.name", "object", "Наименование", FieldKind.String,
                    required: true, sortOrder: 1, xmlPath: "/Документ/Объект/Наименование"),
                SchemaField.Define(
                    "tep.area", "tep", "Площадь", FieldKind.Number,
                    required: true, sortOrder: 2, xmlPath: "/Документ/ТЭП/Площадь",
                    max: 1_000_000),
            ],
            now,
            "test");

        context.SchemaVersions.Add(schema);
        await context.SaveChangesAsync();

        context.SchemaPackageFiles.Add(
            new SchemaPackageFile(
                schema,
                SchemaFileKind.Xsd,
                "01.71.xsd",
                "application/xml",
                System.Text.Encoding.UTF8.GetBytes(Xsd),
                now,
                "test"));

        await context.SaveChangesAsync();
    }

    /// <summary>Схема выгрузки: объект раньше ТЭП, порядок обратный порядку каталога.</summary>
    private const string Xsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.71"
                   xmlns="urn:memorandum:note:01.71"
                   elementFormDefault="qualified">
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Объект" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="Наименование" type="xs:string" minOccurs="0" />
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
                <xs:element name="ТЭП" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="Площадь" type="xs:decimal" minOccurs="0" />
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;
}
