using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Admin;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts.Organizations;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// Полнота админских перечней: фильтры документов, пользователи, журналы,
/// удаление версии схемы.
/// </summary>
public sealed class AdminDirectoryApiTests : IClassFixture<ApiFixture>
{
    private const string FreeSchemaCode = "03.41";
    private const string DefaultSchemaCode = "03.42";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public AdminDirectoryApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Admin_stats_route_returns_documented_counters()
    {
        var (session, _) = await AdminAsync();
        using var response = await session.GetAsync("/api/v1/admin/stats");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        foreach (var key in new[] { "organizations", "users", "projects", "documents", "schemas" })
            Assert.True(body.RootElement.GetProperty(key).GetInt32() >= 0);
    }

    [Fact]
    public async Task Admin_documents_filter_by_organization_and_schema()
    {
        var (session, userId) = await AdminAsync();
        var documentId = await CreateDocumentAsync(session);

        await using var context = _fixture.NewContext();
        var document = await context.Documents.SingleAsync(item => item.Id == documentId);

        using var byOrganization = await session.GetAsync(
            $"/api/v1/admin/documents?orgId={document.OrganizationId}");
        using var bySchema = await session.GetAsync(
            $"/api/v1/admin/documents?schemaCode={FreeSchemaCode}");
        using var unknownSchema = await session.GetAsync("/api/v1/admin/documents?schemaCode=99.99");

        var organizationPage = await byOrganization.Content.ReadFromJsonAsync<AdminDocumentPageHttpResponse>(Json);
        var schemaPage = await bySchema.Content.ReadFromJsonAsync<AdminDocumentPageHttpResponse>(Json);
        var emptyPage = await unknownSchema.Content.ReadFromJsonAsync<AdminDocumentPageHttpResponse>(Json);

        Assert.All(organizationPage!.Items, item => Assert.NotEqual(0, item.Id));
        Assert.Contains(organizationPage.Items, item => item.Id == documentId);
        Assert.Contains(schemaPage!.Items, item => item.Id == documentId);
        Assert.Empty(emptyPage!.Items);
    }

    [Fact]
    public async Task Admin_documents_sort_by_title()
    {
        var (session, _) = await AdminAsync();
        await CreateDocumentAsync(session);

        using var first = await session.GetAsync("/api/v1/admin/documents?sort=title&pageSize=100");
        using var unknown = await session.GetAsync("/api/v1/admin/documents?sort=random");

        var page = await first.Content.ReadFromJsonAsync<AdminDocumentPageHttpResponse>(Json);

        Assert.Equal(
            page!.Items.Select(item => item.Title).OrderBy(title => title, StringComparer.Ordinal),
            page.Items.Select(item => item.Title));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task Admin_users_list_reports_organization_and_role()
    {
        var (session, userId) = await AdminAsync();

        using var response = await session.GetAsync("/api/v1/admin/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var users = await response.Content.ReadFromJsonAsync<AdminUserHttpResponse[]>(Json);
        var self = Assert.Single(users!, user => user.Id == userId);

        Assert.True(self.IsServiceAdmin);
        Assert.Equal("OrgAdmin", self.Role);
        Assert.NotNull(self.OrganizationName);

        using var filtered = await session.GetAsync("/api/v1/admin/users?role=Viewer");
        var viewers = await filtered.Content.ReadFromJsonAsync<AdminUserHttpResponse[]>(Json);

        Assert.DoesNotContain(viewers!, user => user.Id == userId);
    }

    [Fact]
    public async Task Admin_users_reject_unknown_role()
    {
        var (session, _) = await AdminAsync();

        using var response = await session.GetAsync("/api/v1/admin/users?role=tester");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("INVALID_FORMAT", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Blocking_user_closes_access_and_own_account_is_protected()
    {
        var (session, userId) = await AdminAsync();

        var invite = await session.IssueInviteCodeAsync();
        var member = await Session.StartAsync(Client);
        var memberEmail = $"blocked-{Guid.NewGuid():N}@example.ru";
        var memberId = await member.AcceptInviteAsync(invite.Code, memberEmail);
        await member.LoginAsync(memberEmail);

        using var own = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{userId}",
            JsonContent.Create(new { isActive = false }));

        using var patched = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{memberId}",
            JsonContent.Create(new { isActive = false }));

        Assert.Equal(HttpStatusCode.Conflict, own.StatusCode);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);

        var blocked = await patched.Content.ReadFromJsonAsync<AdminUserHttpResponse>(Json);
        Assert.False(blocked!.IsActive);

        // Закрытая учётная запись не входит: вход отвечает отказом.
        using var login = await member.PostAsync(
            "/api/v1/auth/login",
            new { email = memberEmail, password = "password123" });

        Assert.False(login.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
    }

    [Fact]
    public async Task Admin_schema_list_exposes_default_state_and_document_count_by_kind_and_code()
    {
        var (session, _) = await AdminAsync();
        await PrepareDefaultSchemaTestDataAsync();
        using var response = await session.GetAsync("/api/v1/admin/schema-versions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var versions = json.RootElement.EnumerateArray().ToArray();
        // [fix(backend-ci)] PrepareDefaultSchemaTestDataAsync регистрирует дефолтную схему "03.43" (а не DefaultSchemaCode "03.42").
        Assert.Contains(versions, item => item.GetProperty("code").GetString() == "03.43"
            && item.GetProperty("kind").GetString() == "explanatory-note"
            && item.GetProperty("isDefault").GetBoolean()
            && item.GetProperty("documentsCount").GetInt32() >= 0);
    }

    [Fact]
    public async Task Schema_version_deletion_is_blocked_by_documents()
    {
        var (session, _) = await AdminAsync();
        await CreateDocumentAsync(session);

        using var inUse = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/admin/schema-versions/{FreeSchemaCode}?kind=explanatory-note",
            content: null);

        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
        Assert.Contains("SCHEMA_IN_USE", await inUse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Schema_version_without_documents_is_deleted()
    {
        var (session, _) = await AdminAsync();
        await PrepareSchemaTestDataAsync();

        using var deleted = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/admin/schema-versions/{DefaultSchemaCode}?kind=explanatory-note",
            content: null);

        var raw = await deleted.Content.ReadAsStringAsync();
        Assert.True(deleted.StatusCode == HttpStatusCode.NoContent, $"Удаление не прошло: {raw}");

        await using var context = _fixture.NewContext();
        Assert.False(await context.SchemaVersions.AnyAsync(version => version.Code == DefaultSchemaCode));
    }

    [Fact]
    public async Task Reassigning_default_allows_deleting_previous_empty_default()
    {
        var (session, _) = await AdminAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var previousCode = $"R{suffix}1";
        var nextCode = $"R{suffix}2";
        // [fix(backend-ci)] Переименовано из context в seedContext: ниже в этом же методе объявлена переменная context (устраняет CS0136).
        await using (var seedContext = _fixture.NewContext())
        {
            foreach (var existingDefault in await seedContext.SchemaVersions
                         .Where(version => version.Kind == "explanatory-note" && version.IsDefault).ToListAsync())
                existingDefault.UnmarkDefault(DateTime.UtcNow, "test");
            await seedContext.SaveChangesAsync();
            seedContext.SchemaVersions.Add(Build(previousCode, isDefault: true));
            seedContext.SchemaVersions.Add(Build(nextCode, isDefault: false));
            await seedContext.SaveChangesAsync();
        }

        using var reassigned = await session.PostAsync(
            $"/api/v1/admin/schema-versions/{nextCode}/default?kind=explanatory-note", new { });
        var responseText = await reassigned.Content.ReadAsStringAsync();
        Assert.True(reassigned.StatusCode == HttpStatusCode.OK, responseText);

        using var deleted = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/admin/schema-versions/{previousCode}?kind=explanatory-note",
            content: null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        await using var context = _fixture.NewContext();
        Assert.True(await context.SchemaVersions.AnyAsync(version => version.Kind == "explanatory-note"
            && version.Code == nextCode && version.IsDefault));
        Assert.False(await context.SchemaVersions.AnyAsync(version => version.Kind == "explanatory-note"
            && version.Code == previousCode));
    }

    // [fix(backend-schema-delete)] Регрессионный тест: создание документа -> /validate -> soft-delete документа -> удаление схемы (204).
    [Fact]
    public async Task Schema_version_with_only_soft_deleted_checked_document_can_be_deleted()
    {
        var (session, _) = await AdminAsync();
        var code = $"D{Guid.NewGuid():N}"[..10];
        await using (var seedContext = _fixture.NewContext())
        {
            seedContext.SchemaVersions.Add(Build(code, isDefault: false));
            await seedContext.SaveChangesAsync();
        }

        using var project = await session.PostAsync(
            "/api/v1/projects",
            new
            {
                name = $"Удаление {Guid.NewGuid():N}"[..20],
                objectName = "Объект для проверки удаления схемы",
                workType = "Construction",
                objectKind = "NonIndustrial",
                addressText = "г. Екатеринбург, ул. Ленина, 1",
            });
        Assert.Equal(HttpStatusCode.Created, project.StatusCode);
        var projectId = JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(
            await project.Content.ReadAsStringAsync(), Json)!.Project.Id;

        using var createdDoc = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = $"Док {Guid.NewGuid():N}"[..16], schemaCode = code });
        Assert.Equal(HttpStatusCode.Created, createdDoc.StatusCode);
        var docId = JsonSerializer.Deserialize<DocumentHttpResponse>(
            await createdDoc.Content.ReadAsStringAsync(), Json)!.Id;

        using var validated = await session.PostAsync($"/api/v1/documents/{docId}/validate", new { });
        Assert.Equal(HttpStatusCode.OK, validated.StatusCode);

        using var deletedDoc = await session.SendAsync(HttpMethod.Delete, $"/api/v1/documents/{docId}", content: null);
        Assert.Equal(HttpStatusCode.NoContent, deletedDoc.StatusCode);

        using var deletedSchema = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/admin/schema-versions/{code}?kind=explanatory-note",
            content: null);
        var raw = await deletedSchema.Content.ReadAsStringAsync();
        Assert.True(deletedSchema.StatusCode == HttpStatusCode.NoContent, $"Удаление схемы не прошло: {raw}");

        await using var checkContext = _fixture.NewContext();
        Assert.False(await checkContext.SchemaVersions.AnyAsync(v => v.Code == code));
    }

    [Fact]
    public async Task Deleting_same_code_only_removes_the_requested_kind()
    {
        var (session, _) = await AdminAsync();
        var code = $"Z{Guid.NewGuid():N}"[..9];
        await using (var context = _fixture.NewContext())
        {
            if (!await context.SchemaVersions.AnyAsync(version => version.Code == code && version.Kind == "explanatory-note"))
                context.SchemaVersions.Add(Build(code, isDefault: false, kind: "explanatory-note"));
            if (!await context.SchemaVersions.AnyAsync(version => version.Code == code && version.Kind == "assignment"))
                context.SchemaVersions.Add(Build(code, isDefault: false, kind: "assignment"));
            await context.SaveChangesAsync();
        }

        using var deleted = await session.SendAsync(HttpMethod.Delete,
            $"/api/v1/admin/schema-versions/{code}?kind=assignment", content: null);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await using var verify = _fixture.NewContext();
        Assert.True(await verify.SchemaVersions.AnyAsync(version => version.Code == code && version.Kind == "explanatory-note"));
        Assert.False(await verify.SchemaVersions.AnyAsync(version => version.Code == code && version.Kind == "assignment"));
    }

    [Fact]
    public async Task Deleting_default_version_is_conflict()
    {
        var (session, _) = await AdminAsync();
        await PrepareDefaultSchemaTestDataAsync();

        using var response = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/admin/schema-versions/03.43?kind=explanatory-note",
            content: null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Audit_journal_returns_actions_with_author()
    {
        var (session, _) = await AdminAsync();
        await CreateDocumentAsync(session);

        using var response = await session.GetAsync("/api/v1/admin/audit?entity=Document");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await response.Content.ReadFromJsonAsync<AuditPageHttpResponse>(Json);

        Assert.NotEmpty(page!.Items);
        Assert.Equal("Document", page.Items[0].Entity);
        Assert.NotNull(page.Items[0].UserName);
        Assert.True(page.Total >= page.Items.Count);
    }

    [Fact]
    public async Task Errors_journal_requires_known_level()
    {
        var (session, _) = await AdminAsync();

        using var unknown = await session.GetAsync("/api/v1/admin/errors?level=Blocker");
        using var valid = await session.GetAsync("/api/v1/admin/errors?level=Error");

        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);

        var page = await valid.Content.ReadFromJsonAsync<AppErrorPageHttpResponse>(Json);

        Assert.All(page!.Items, error => Assert.Equal("Error", error.Level));
    }

    [Fact]
    public async Task New_admin_routes_require_service_admin()
    {
        var session = await Session.StartAsync(Client);
        var email = $"plain-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Наблюдатель");
        await session.LoginAsync(email);

        using var users = await session.GetAsync("/api/v1/admin/users");
        using var audit = await session.GetAsync("/api/v1/admin/audit");
        using var errors = await session.GetAsync("/api/v1/admin/errors");
        using var delete = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/admin/schema-versions/{FreeSchemaCode}",
            content: null);
        using var setDefault = await session.PostAsync(
            $"/api/v1/admin/schema-versions/{FreeSchemaCode}/default?kind=explanatory-note", new { });

        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, audit.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, errors.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, setDefault.StatusCode);
    }

    /// <summary>Сеанс администратора сервиса и его идентификатор.</summary>
    private async Task<(Session Session, long UserId)> AdminAsync()
    {
        var session = await Session.StartAsync(Client);
        var email = $"directory-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Админка");
        await session.LoginAsync(email);

        await using var context = _fixture.NewContext();
        var user = await context.Users.SingleAsync(item => item.Id == userId);
        user.SetServiceAdmin(true, DateTime.UtcNow, "test");
        await context.SaveChangesAsync();

        return (session, userId);
    }

    /// <summary>Проект и документ по версии <see cref="FreeSchemaCode"/>.</summary>
    private async Task<long> CreateDocumentAsync(Session session)
    {
        await PrepareSchemaTestDataAsync();

        using var project = await session.PostAsync(
            "/api/v1/projects",
            new
            {
                name = $"Админка {Guid.NewGuid():N}"[..20],
                objectName = "Многоквартирный жилой дом",
                workType = "Construction",
                objectKind = "NonIndustrial",
                addressText = "г. Екатеринбург, ул. Ленина, 15",
            });

        var projectRaw = await project.Content.ReadAsStringAsync();
        Assert.True(project.StatusCode == HttpStatusCode.Created, $"Проект не создан: {projectRaw}");
        var projectId = JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(projectRaw, Json)!.Project.Id;

        using var document = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = $"Записка {Guid.NewGuid():N}", schemaCode = FreeSchemaCode });

        var documentRaw = await document.Content.ReadAsStringAsync();
        Assert.True(document.StatusCode == HttpStatusCode.Created, $"Документ не создан: {documentRaw}");

        return JsonSerializer.Deserialize<DocumentHttpResponse>(documentRaw, Json)!.Id;
    }

    /// <summary>Версия схемы без документов: её можно удалить.</summary>
    private async Task PrepareSchemaTestDataAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(version => version.Code == FreeSchemaCode))
            return;

        context.SchemaVersions.Add(Build(FreeSchemaCode, isDefault: false));
        context.SchemaVersions.Add(Build(DefaultSchemaCode, isDefault: false));
        await context.SaveChangesAsync();
    }

    /// <summary>Версия по умолчанию: удалять нельзя, пока не назначена другая.</summary>
    private async Task PrepareDefaultSchemaTestDataAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(version => version.Code == "03.43"))
            return;

        context.SchemaVersions.Add(Build("03.43", isDefault: true));
        await context.SaveChangesAsync();
    }

    private static SchemaVersion Build(string code, bool isDefault, string kind = DocumentKinds.Default)
    {
        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(kind, null, code, $"Редакция {code}", now, now, "test");

        schema.MarkCompiled(
            "main.xsd",
            $"urn:{code}",
            [SchemaField.Define("tep.area", "tep", "Площадь", FieldKind.Number, required: false, sortOrder: 1)],
            now,
            "test");

        if (isDefault)
            schema.MarkDefault(now, "test");

        return schema;
    }
}
