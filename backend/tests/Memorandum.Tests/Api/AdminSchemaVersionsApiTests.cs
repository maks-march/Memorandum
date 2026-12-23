using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт загрузки схемы: файл XSD, компиляция и каталог полей из структуры.
/// </summary>
/// <remarks>
/// Источник шаблона — только схема: архив и манифест не принимаются, поля собираются
/// по объявлениям элементов, поэтому и проверки здесь про схему, а не про архив.
/// </remarks>
public sealed class AdminSchemaVersionsApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string NoteXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.08"
                   xmlns="urn:memorandum:note:01.08"
                   elementFormDefault="qualified">
          <xs:element name="Документ">
            <xs:annotation><xs:documentation>Пояснительная записка</xs:documentation></xs:annotation>
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Наименование" type="xs:string">
                  <xs:annotation><xs:documentation>Наименование объекта</xs:documentation></xs:annotation>
                </xs:element>
                <xs:element name="Площадь" type="xs:decimal" minOccurs="0" />
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    /// <summary>Схема Construction с длинным описанием и перечислением в каталоге.</summary>
    private static string LongRootDocumentationXsd()
    {
        var documentation = $"Пояснительная записка. {new string('д', 540)}";

        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Construction">
                <xs:annotation><xs:documentation>{documentation}</xs:documentation></xs:annotation>
                <xs:complexType><xs:sequence>
                  <xs:element name="EstimateType">
                    <xs:simpleType><xs:restriction base="xs:string">
                      <xs:enumeration value="base"><xs:annotation><xs:documentation>Базовый</xs:documentation></xs:annotation></xs:enumeration>
                      <xs:enumeration value="summary"><xs:annotation><xs:documentation>Сводный</xs:documentation></xs:annotation></xs:enumeration>
                    </xs:restriction></xs:simpleType>
                  </xs:element>
                  <xs:element name="Name" type="xs:string" />
                </xs:sequence></xs:complexType>
              </xs:element>
            </xs:schema>
            """;
    }

    /// <summary>Схема без targetNamespace: так выгружается XSD Минстроя.</summary>
    private const string NoNamespaceXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Номер" type="xs:string" />
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private readonly ApiFixture _fixture;

    public AdminSchemaVersionsApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Upload_requires_service_admin()
    {
        var (session, _) = await SessionWithUserAsync();

        using var response = await UploadAsync(session, NoteXsd, "01.08", "Редакция 01.08");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Setting_default_requires_antiforgery_token()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);
        session.ClearCsrfToken();
        using var response = await session.PostAsync(
            "/api/v1/admin/schema-versions/01.09/default?kind=explanatory-note", new { });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_requires_antiforgery_token()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, NoteXsd, "01.08", "Редакция 01.08", withToken: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_compiles_schema_and_publishes_field_catalog()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, NoteXsd, "01.09", "Редакция 01.09");

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Загрузка не прошла ({(int)response.StatusCode}): {raw}");

        var version = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;

        Assert.Equal("01.09", version.Code);
        Assert.Equal("note.xsd", version.EntryPoint);
        Assert.Equal("urn:memorandum:note:01.08", version.TargetNamespace);
        Assert.Null(version.CompileMessage);
        Assert.NotNull(version.CompiledAt);
        Assert.NotNull(version.PublishedAt);
        Assert.Equal(64, version.Sha256!.Length);
        Assert.Equal(2, version.FieldCount);
        Assert.Equal(DocumentKinds.Default, version.Kind);
        Assert.Equal("Пояснительная записка", version.KindTitle);

        // Файл схемы сохранился в базе целиком: пересборка читает его оттуда.
        var file = Assert.Single(version.Files);
        Assert.Equal("note.xsd", file.Path);

        await using var context = _fixture.NewContext();
        var stored = await context.SchemaVersions
            .Include(item => item.Fields)
            .Include(item => item.PackageFiles)
            .SingleAsync(item => item.Code == "01.09");

        Assert.Equal(2, stored.Fields.Count);
        Assert.Single(stored.PackageFiles);
        Assert.True(stored.IsRunnable);

        // Каталог собран из структуры схемы: путь в XML, обязательность, подпись.
        var name = Assert.Single(stored.Fields, field => field.FieldId.EndsWith("Наименование", StringComparison.Ordinal));

        Assert.Equal("/Документ/Наименование", name.XmlPath);
        Assert.True(name.Required);
        Assert.Equal("Наименование объекта", name.Label);
    }

    [Fact]
    public async Task Upload_with_long_root_documentation_saves_file_catalog_and_dictionary()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);
        var code = $"X{Guid.NewGuid():N}"[..13];
        var xsd = LongRootDocumentationXsd();

        using var response = await UploadAsync(
            session,
            xsd,
            code,
            "Пояснительная записка с длинным описанием",
            rootSection: "Construction");

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Загрузка не прошла ({(int)response.StatusCode}): {raw}");

        var version = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;
        Assert.Equal(code, version.Code);
        Assert.Equal(2, version.FieldCount);
        Assert.Null(version.CompileMessage);
        Assert.Single(version.Files);

        var originalBytes = Encoding.UTF8.GetBytes(xsd);
        await using var context = _fixture.NewContext();
        var stored = await context.SchemaVersions
            .Include(item => item.Sections)
            .Include(item => item.Fields)
            .Include(item => item.PackageFiles)
            .SingleAsync(item => item.Code == code);

        var section = Assert.Single(stored.Sections);
        Assert.Equal("Пояснительная записка.", section.Title);
        Assert.InRange(section.Title.Length, 1, SchemaSection.TitleMaxLength);
        Assert.Equal(originalBytes, Assert.Single(stored.PackageFiles).Content);
        Assert.Equal(2, stored.Fields.Count);
        Assert.Equal(2, await context.Dictionaries.CountAsync(item =>
            item.Version == code && item.ReferenceCode == "estimatetype"));
    }

    [Fact]
    public async Task Schema_without_target_namespace_is_accepted()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, NoNamespaceXsd, "01.14", "Редакция без пространства имён");

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Загрузка не прошла ({(int)response.StatusCode}): {raw}");

        var version = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;

        // Выгрузка Минстроя пространства имён не объявляет — это рабочий комплект.
        Assert.Null(version.TargetNamespace);
        Assert.Null(version.CompileMessage);
        Assert.Equal(1, version.FieldCount);
    }

    [Fact]
    public async Task Upload_with_broken_schema_is_unprocessable()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        var broken = NoteXsd.Replace(
            "type=\"xs:decimal\"",
            "type=\"НетТакого\"",
            StringComparison.Ordinal);

        var code = $"B{Guid.NewGuid():N}"[..13];
        using var response = await UploadAsync(session, broken, code, "Редакция с ошибкой");

        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("SCHEMA_COMPILE_FAILED", body);
        Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);

        await using var context = _fixture.NewContext();
        Assert.False(await context.SchemaVersions.AnyAsync(item => item.Code == code));
        Assert.False(await context.SchemaPackageFiles.AnyAsync(item => item.SchemaVersion!.Code == code));
    }

    [Fact]
    public async Task Archive_instead_of_schema_is_bad_request()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var form = new MultipartFormDataContent
        {
            { new StringContent("01.08"), "code" },
            { new StringContent("Редакция 01.08"), "title" },
        };

        var archive = new ByteArrayContent(Encoding.UTF8.GetBytes("not a schema"));
        archive.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        form.Add(archive, "zip", "package.zip");

        using var response = await session.PostAsync("/api/v1/admin/schema-versions", (HttpContent)form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("xsd", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_rejects_non_xsd_file()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, NoteXsd, "01.08", "Редакция 01.08", fileName: "schema.xml");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Upload_without_file_is_bad_request()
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

        // Нерабочая схема не публикует версию, поэтому её файл можно заменить.
        using var broken = await UploadAsync(
            session,
            NoteXsd.Replace("type=\"xs:decimal\"", "type=\"НетТакого\"", StringComparison.Ordinal),
            "01.12",
            "Редакция 01.12",
            isActive: false);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, broken.StatusCode);

        using var fixedSchema = await UploadAsync(session, NoteXsd, "01.12", "Редакция 01.12", isActive: false);

        Assert.Equal(HttpStatusCode.Created, fixedSchema.StatusCode);

        await using var context = _fixture.NewContext();
        var version = await context.SchemaVersions.SingleAsync(item => item.Code == "01.12");

        Assert.NotNull(version.CompiledAt);
        Assert.Null(version.CompileMessage);
    }

    [Fact]
    public async Task Upload_fills_package_of_unpublished_version()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        // Версия заведена заранее без файла: так выглядит редакция, к которой
        // схему подгружают позже. Пока она не скомпилирована, её можно наполнить.
        await CreateEmptyTestVersionAsync("01.10", "Редакция 01.10");

        using var response = await UploadAsync(session, NoteXsd, "01.10", "Редакция 01.10 (схема)");

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Загрузка не прошла ({(int)response.StatusCode}): {raw}");

        var version = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;

        Assert.Equal("Редакция 01.10 (схема)", version.Title);
        Assert.Single(version.Files);
        Assert.Equal(2, version.FieldCount);
        Assert.Equal(1, await CountPackagesAsync());
    }

    [Fact]
    public async Task Published_version_is_not_replaced_by_another_package()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var first = await UploadAsync(session, NoteXsd, "01.11", "Редакция 01.11");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // Другая схема под тем же кодом: опубликованная версия неизменяема.
        var other = NoteXsd.Replace("name=\"Площадь\"", "name=\"Площадь2\"", StringComparison.Ordinal);
        using var second = await UploadAsync(session, other, "01.11", "Редакция 01.11 (правка)");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("SCHEMA_IMMUTABLE", await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_of_same_schema_reports_no_change()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var first = await UploadAsync(session, NoteXsd, "01.13", "Редакция 01.13");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        await using var before = _fixture.NewContext();
        var compiledAt = (await before.SchemaVersions.SingleAsync(item => item.Code == "01.13")).CompiledAt;

        // Тот же файл: файл не переписывается, ответ — 200 с прежней версией.
        using var second = await UploadAsync(session, NoteXsd, "01.13", "Редакция 01.13");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        await using var after = _fixture.NewContext();
        var version = await after.SchemaVersions.SingleAsync(item => item.Code == "01.13");

        Assert.Equal(compiledAt, version.CompiledAt);
        Assert.Equal(1, await after.SchemaPackageFiles.CountAsync(file => file.SchemaVersion!.Code == "01.13"));
    }

    [Fact]
    public async Task Upload_stores_kind_title()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(
            session,
            NoteXsd,
            "01.15",
            "Экспертные заключения 01.15",
            kind: "expert-opinion",
            kindTitle: "Заключение эксперта");

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Загрузка не прошла ({(int)response.StatusCode}): {raw}");

        var version = JsonSerializer.Deserialize<SchemaVersionDetailsHttpResponse>(raw, Json)!;

        // Вид — произвольная строка администратора, название хранится у версии.
        Assert.Equal("expert-opinion", version.Kind);
        Assert.Equal("Заключение эксперта", version.KindTitle);
    }

    [Fact]
    public async Task Upload_rejects_malformed_kind()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, NoteXsd, "01.16", "Редакция 01.16", kind: "Экспертное заключение");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("INVALID_FORMAT", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_validates_metadata()
    {
        var (session, _) = await SessionWithUserAsync(serviceAdmin: true);

        using var response = await UploadAsync(session, NoteXsd, code: "01 08", title: "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadAsStringAsync();

        Assert.Contains("code", problem);
        Assert.Contains("title", problem);
    }

    /// <summary>Версия без файла схемы: состояние «редакция заведена, схема ещё не загружена».</summary>
    private async Task CreateEmptyTestVersionAsync(string code, string title)
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(version => version.Code == code))
            return;

        context.SchemaVersions.Add(
            SchemaVersion.Register(DocumentKinds.Default, null, code, title, DateTime.UtcNow, DateTime.UtcNow, "test"));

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
        string xsd,
        string? code,
        string? title,
        bool withToken = true,
        bool isActive = true,
        string fileName = "note.xsd",
        string? kind = null,
        string? kindTitle = null,
        string? rootSection = null)
    {
        var form = new MultipartFormDataContent();

        if (code is not null)
            form.Add(new StringContent(code), "code");

        if (title is not null)
            form.Add(new StringContent(title), "title");

        if (kind is not null)
            form.Add(new StringContent(kind), "kind");

        if (kindTitle is not null)
            form.Add(new StringContent(kindTitle), "kindTitle");

        if (rootSection is not null)
            form.Add(new StringContent(rootSection), "rootSection");

        form.Add(new StringContent(isActive ? "true" : "false"), "isActive");

        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(xsd));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        form.Add(file, "xsd", fileName);

        if (!withToken)
            session.ClearCsrfToken();

        return session.PostAsync("/api/v1/admin/schema-versions", (HttpContent)form);
    }
}
