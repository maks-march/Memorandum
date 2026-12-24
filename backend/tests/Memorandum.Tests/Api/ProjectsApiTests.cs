using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;
using Memorandum.Domain.Users;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт проектов: список, карточка, счётчики документов.
/// Проекты заводятся через домен, ответы читаются как обычный клиент.
/// </summary>
public sealed class ProjectsApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public ProjectsApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Projects_require_authentication()
    {
        using var response = await Client.GetAsync("/api/v1/projects");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task New_organization_has_empty_page()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/projects");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await response.Content.ReadFromJsonAsync<PagedHttpResponse<ProjectHttpResponse>>(Json);

        Assert.NotNull(page);
        Assert.Empty(page!.Items);
        Assert.Equal(0, page.Total);
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.PageSize);
    }

    [Fact]
    public async Task List_returns_projects_of_own_organization_with_documents_count()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        var projectId = await CreateTestProjectAsync(userId, "Жилой комплекс № 1", documents: 2);

        using var response = await session.GetAsync("/api/v1/projects");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await response.Content.ReadFromJsonAsync<PagedHttpResponse<ProjectHttpResponse>>(Json);
        var item = Assert.Single(page!.Items);

        Assert.Equal(projectId, item.Id);
        Assert.Equal("Жилой комплекс № 1", item.Name);
        Assert.Equal("Construction", item.WorkType);
        Assert.Equal("NonIndustrial", item.ObjectKind);
        Assert.Equal(2, item.DocumentsCount);
        Assert.Equal(userId, item.Responsible!.Id);
        Assert.False(item.IsArchived);
    }

    [Fact]
    public async Task Details_returns_counts_by_status()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        var projectId = await CreateTestProjectAsync(userId, "Реконструкция корпуса", documents: 1);

        using var response = await session.GetAsync($"/api/v1/projects/{projectId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var details = await response.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json);

        Assert.Equal(projectId, details!.Project.Id);
        Assert.Equal(1, details.Documents.Total);
        Assert.Equal(1, details.Documents.Draft);
        Assert.Equal(0, details.Documents.Verified);
    }

    [Fact]
    public async Task Documents_count_is_separate_endpoint()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        var projectId = await CreateTestProjectAsync(userId, "Корпус № 2", documents: 3);

        using var response = await session.GetAsync($"/api/v1/projects/{projectId}/documents/count");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var counts = await response.Content.ReadFromJsonAsync<ProjectDocumentsCountHttpResponse>(Json);

        Assert.Equal(3, counts!.Total);
        Assert.Equal(3, counts.Draft);
    }

    [Fact]
    public async Task Foreign_project_is_hidden_behind_404()
    {
        var owner = await Session.StartAsync(Client);
        var ownerId = await RegisterAndLoginAsync(owner);
        var projectId = await CreateTestProjectAsync(ownerId, "Чужой проект", documents: 0);

        var stranger = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(stranger);

        using var response = await stranger.GetAsync($"/api/v1/projects/{projectId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Missing_project_returns_404()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/projects/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Archive_filter_separates_archived_projects()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        var active = await CreateTestProjectAsync(userId, "Активный", documents: 0);
        var archived = await CreateTestProjectAsync(userId, "Архивный", documents: 0, archive: true);

        using var all = await session.GetAsync("/api/v1/projects");
        using var onlyArchived = await session.GetAsync("/api/v1/projects?archived=true");
        using var onlyActive = await session.GetAsync("/api/v1/projects?archived=false");

        var allPage = await all.Content.ReadFromJsonAsync<PagedHttpResponse<ProjectHttpResponse>>(Json);
        var archivedPage = await onlyArchived.Content.ReadFromJsonAsync<PagedHttpResponse<ProjectHttpResponse>>(Json);
        var activePage = await onlyActive.Content.ReadFromJsonAsync<PagedHttpResponse<ProjectHttpResponse>>(Json);

        Assert.Equal(2, allPage!.Total);
        Assert.Equal(archived, Assert.Single(archivedPage!.Items).Id);
        Assert.Equal(active, Assert.Single(activePage!.Items).Id);
    }

    [Fact]
    public async Task Page_size_above_limit_is_rejected()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/projects?pageSize=500");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private async Task<long> RegisterAndLoginAsync(Session session)
    {
        var email = $"projects-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Ромашка");
        await session.LoginAsync(email);

        return userId;
    }

    /// <summary>Проект и документы в нём: схема берётся действующая.</summary>
    private async Task<long> CreateTestProjectAsync(
        long userId,
        string name,
        int documents,
        bool archive = false)
    {
        await using var context = _fixture.NewContext();

        var user = await context.Users.SingleAsync(item => item.Id == userId);
        var organization = await context.Organizations
            .Include(item => item.Memberships)
            .SingleAsync(item => item.Id == user.ActiveOrganizationId);

        var now = DateTime.UtcNow;

        var project = Project.Create(
            organization,
            name,
            "Многоквартирный жилой дом",
            WorkType.Construction,
            ObjectKind.NonIndustrial,
            now,
            addressText: "г. Екатеринбург, ул. Ленина, 15",
            createdBy: "test");

        project.AddMember(userId, organization.Id, now, "test");
        project.AssignResponsible(userId, now, "test");

        if (archive)
            project.Archive(now, "test");

        context.Projects.Add(project);

        // Версия схемы — общая на стенд: код версии уникален, и вторая такая же не создастся.
        var schema = await context.SchemaVersions.FirstOrDefaultAsync(item => item.Code == "01.07");

        if (schema is null)
        {
            schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.07", "Редакция 01.07", now, now, "test");
            context.SchemaVersions.Add(schema);
        }

        await context.SaveChangesAsync();

        for (var index = 0; index < documents; index++)
        {
            var document = Document.Create(project, organization, schema, $"Записка - ред. {index + 1}", now, "test");
            context.Documents.Add(document);
        }

        await context.SaveChangesAsync();

        return project.Id;
    }
}
