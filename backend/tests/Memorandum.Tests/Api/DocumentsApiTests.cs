using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;
using Memorandum.Domain.Users;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт документов: список с фильтрами, создание в проекте,
/// архив и восстановление.
/// </summary>
public sealed class DocumentsApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public DocumentsApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Documents_require_authentication()
    {
        using var response = await Client.GetAsync("/api/v1/documents");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task List_returns_documents_of_organization_with_project_name_and_status_code()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Жилой комплекс № 1", documentTitles: ["Записка - ред. 1"]);

        using var response = await session.GetAsync("/api/v1/documents");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await response.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);
        var item = Assert.Single(page!.Items);

        Assert.Equal(projectId, item.ProjectId);
        Assert.Equal("Жилой комплекс № 1", item.ProjectName);
        Assert.Equal("Записка - ред. 1", item.Title);
        Assert.Equal("draft", item.Status);
        Assert.Equal("01.07", item.SchemaCode);
        Assert.Equal("ООО Ромашка", item.OrganizationName);
    }

    [Fact]
    public async Task Project_filter_returns_only_documents_of_that_project()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        var first = await CreateTestProjectAsync(userId, "Первый", documentTitles: ["Записка A"]);
        await CreateTestProjectAsync(userId, "Второй", documentTitles: ["Записка B"]);

        using var byQuery = await session.GetAsync($"/api/v1/documents?projectId={first}");
        using var byPath = await session.GetAsync($"/api/v1/projects/{first}/documents");

        var queryPage = await byQuery.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);
        var pathPage = await byPath.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);

        Assert.Equal("Записка A", Assert.Single(queryPage!.Items).Title);
        Assert.Equal("Записка A", Assert.Single(pathPage!.Items).Title);
    }

    [Fact]
    public async Task Search_and_status_filters_narrow_the_list()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        await CreateTestProjectAsync(userId, "Проект", documentTitles: ["Пояснительная записка", "Смета"]);

        using var search = await session.GetAsync("/api/v1/documents?q=смета");

        var page = await search.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);

        Assert.Equal("Смета", Assert.Single(page!.Items).Title);

        // Статус фильтруется тем же кодом, что приходит в ответе (has_errors).
        using var wrongStatus = await session.GetAsync("/api/v1/documents?status=archived");
        var empty = await wrongStatus.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);

        Assert.Empty(empty!.Items);
    }

    [Fact]
    public async Task Status_filter_accepts_code_from_response()
    {
        // Экран подставляет в фильтр код из ответа: has_errors должен приниматься.
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Статусы в фильтре", ["Черновик", "С ошибками"]);

        await using (var context = _fixture.NewContext())
        {
            var document = await context.Documents.FirstAsync(item => item.Title == "С ошибками");
            document.RecordCheck(ok: false, [], DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        using var response = await session.GetAsync("/api/v1/documents?status=has_errors");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await response.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);

        var item = Assert.Single(page!.Items);

        Assert.Equal("С ошибками", item.Title);
        Assert.Equal("has_errors", item.Status);
    }

    [Fact]
    public async Task Unknown_sort_is_rejected_with_field_errors()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/documents?sort=magic");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(problem.TryGetProperty("errors", out var errors));
        Assert.True(errors.TryGetProperty("sort", out _));
    }

    [Fact]
    public async Task Create_returns_created_document_in_draft()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Проект", documentTitles: []);

        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new CreateDocumentHttpRequest("Пояснительная записка", "01.07"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<DocumentHttpResponse>(Json);

        Assert.Equal($"/api/v1/documents/{created!.Id}", response.Headers.Location?.OriginalString);

        Assert.Equal("Пояснительная записка", created!.Title);
        Assert.Equal("draft", created.Status);
        Assert.Equal("01.07", created.SchemaCode);
        Assert.Equal(projectId, created.ProjectId);
    }

    [Fact]
    public async Task Create_rejects_duplicate_title_in_same_project()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Проект", documentTitles: ["Записка"]);

        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new CreateDocumentHttpRequest("Записка", "01.07"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("DOCUMENT_TITLE_DUPLICATE", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_rejects_unknown_schema()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Проект", documentTitles: []);

        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new CreateDocumentHttpRequest("Записка", "99.99"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("SCHEMA_NOT_FOUND", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_in_foreign_project_returns_404()
    {
        var owner = await Session.StartAsync(Client);
        var ownerId = await RegisterAndLoginAsync(owner);
        var projectId = await CreateTestProjectAsync(ownerId, "Чужой", documentTitles: []);

        var stranger = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(stranger);

        using var response = await stranger.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new CreateDocumentHttpRequest("Записка", "01.07"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Archive_and_unarchive_switch_status()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Проект", documentTitles: ["Записка"]);

        var documentId = await DocumentIdAsync(projectId);

        using var archived = await session.PostAsync($"/api/v1/documents/{documentId}/archive", new { });
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);

        await using (var context = _fixture.NewContext())
        {
            var document = await context.Documents.SingleAsync(item => item.Id == documentId);
            Assert.Equal(DocumentStatus.Archived, document.Status);
        }

        using var restored = await session.PostAsync($"/api/v1/documents/{documentId}/unarchive", new { });
        Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);

        await using (var context = _fixture.NewContext())
        {
            var document = await context.Documents.SingleAsync(item => item.Id == documentId);
            Assert.Equal(DocumentStatus.Draft, document.Status);
        }
    }

    [Fact]
    public async Task Document_with_failed_check_is_has_errors_outside()
    {
        // Статус «с ошибками» пишется через подчёркивание: так его ждёт фронт.
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Проверка схемы", ["Записка с замечаниями"]);

        await using (var context = _fixture.NewContext())
        {
            var document = await context.Documents.SingleAsync(item => item.ProjectId == projectId);
            document.RecordCheck(ok: false, [], DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        using var response = await session.GetAsync($"/api/v1/projects/{projectId}/documents");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await response.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);

        Assert.Equal("has_errors", Assert.Single(page!.Items).Status);
    }

    [Fact]
    public async Task Archive_requires_antiforgery_token()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);
        var projectId = await CreateTestProjectAsync(userId, "Проект", documentTitles: ["Записка"]);
        var documentId = await DocumentIdAsync(projectId);

        // Клиент без заголовка: cookie сессии есть, токена нет.
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{documentId}/archive");
        request.Headers.Add("Cookie", $"memo.sid={session.Cookies["memo.sid"]}");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<long> RegisterAndLoginAsync(Session session)
    {
        var email = $"documents-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Ромашка");
        await session.LoginAsync(email);

        return userId;
    }

    private async Task<long> DocumentIdAsync(long projectId)
    {
        await using var context = _fixture.NewContext();
        return await context.Documents
            .Where(document => document.ProjectId == projectId)
            .Select(document => document.Id)
            .SingleAsync();
    }

    /// <summary>Проект организации пользователя и документы в нём.</summary>
    private async Task<long> CreateTestProjectAsync(long userId, string name, IReadOnlyCollection<string> documentTitles)
    {
        await using var context = _fixture.NewContext();

        var user = await context.Users.SingleAsync(item => item.Id == userId);
        var organization = await context.Organizations
            .Include(item => item.Memberships)
            .SingleAsync(item => item.Id == user.ActiveOrganizationId);

        var now = DateTime.UtcNow;

        var project = Project.Create(
            organization, name, "Многоквартирный жилой дом",
            WorkType.Construction, ObjectKind.NonIndustrial, now, createdBy: "test");

        project.AddMember(userId, organization.Id, now, "test");
        context.Projects.Add(project);

        var schema = await context.SchemaVersions.FirstOrDefaultAsync(item => item.Code == "01.07");

        if (schema is null)
        {
            schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.07", "Редакция 01.07", now, now, "test");
            context.SchemaVersions.Add(schema);
        }

        await context.SaveChangesAsync();

        foreach (var title in documentTitles)
        {
            var document = Document.Create(project, organization, schema, title, now, "test");
            context.Documents.Add(document);
        }

        await context.SaveChangesAsync();

        return project.Id;
    }
}
