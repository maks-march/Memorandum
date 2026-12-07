using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Domain.Organizations;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт изменения проектов: создание, правка, архив.
/// Проверяется то, что видит клиент: статусы, тело, права и изоляция организаций.
/// </summary>
public sealed class ProjectCardApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public ProjectCardApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    private static CreateProjectHttpRequest NewProject(string name = "Жилой комплекс № 1") =>
        new(name, "Многоквартирный жилой дом", "Construction", "NonIndustrial",
            AddressText: "г. Екатеринбург, ул. Красина, 4");

    [Fact]
    public async Task Create_requires_authentication()
    {
        using var response = await Client.PostAsJsonAsync("/api/v1/projects", NewProject());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_requires_antiforgery_token()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        // Токен намеренно не отправляется: без него мутация не проходит.
        session.ClearCsrfToken();

        using var response = await session.PostAsync("/api/v1/projects", NewProject());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ANTIFORGERY_TOKEN_INVALID", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Created_project_appears_in_list_with_creator_as_member()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        using var response = await session.PostAsync("/api/v1/projects", NewProject());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var created = await response.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json);

        Assert.Equal("Жилой комплекс № 1", created!.Project.Name);
        Assert.Equal("Construction", created.Project.WorkType);
        Assert.Equal(0, created.Documents.Total);
        Assert.False(created.Project.IsArchived);
        Assert.Contains($"/api/v1/projects/{created.Project.Id}", response.Headers.Location?.ToString());

        using var list = await session.GetAsync("/api/v1/projects");

        var page = await list.Content.ReadFromJsonAsync<PagedHttpResponse<ProjectHttpResponse>>(Json);
        Assert.Equal(created.Project.Id, Assert.Single(page!.Items).Id);

        // Создатель — участник проекта: без этого его нельзя назначить ответственным.
        await using var context = _fixture.NewContext();
        var project = await context.Projects.Include(item => item.Members)
            .SingleAsync(item => item.Id == created.Project.Id);

        Assert.True(project.HasMember(userId));
    }

    [Fact]
    public async Task Responsible_is_assigned_on_create_only_for_organization_member()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        using var response = await session.PostAsync(
            "/api/v1/projects",
            NewProject() with { ResponsibleUserId = userId });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json);

        Assert.Equal(userId, created!.Project.Responsible!.Id);
    }

    [Fact]
    public async Task Responsible_from_another_organization_is_rejected()
    {
        // Чужой пользователь заводится своей регистрацией: у него своя организация.
        var stranger = await Session.StartAsync(Client);
        var strangerId = await stranger.RegisterAsync($"stranger-{Guid.NewGuid():N}@example.ru", "ООО Чужое");

        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.PostAsync(
            "/api/v1/projects",
            NewProject() with { ResponsibleUserId = strangerId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ORGANIZATION_MISMATCH", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Invalid_work_type_is_validation_error_not_500()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.PostAsync(
            "/api/v1/projects",
            NewProject() with { WorkType = "Строительство" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // Ошибка по полю приходит как ValidationProblemDetails: errors["workType"].
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var errors = document.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("workType", out _), errors.ToString());
    }

    [Fact]
    public async Task Duplicate_name_in_organization_is_conflict()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var first = await session.PostAsync("/api/v1/projects", NewProject());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var second = await session.PostAsync("/api/v1/projects", NewProject());

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("REFERENCE_IN_USE", await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Patch_changes_only_given_fields()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var created = await session.PostAsync("/api/v1/projects", NewProject());
        var projectId = (await created.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json))!.Project.Id;

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/projects/{projectId}",
            JsonContent.Create(new UpdateProjectHttpRequest(Name: "Жилой комплекс № 2")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json);

        Assert.Equal("Жилой комплекс № 2", updated!.Project.Name);
        Assert.Equal("Многоквартирный жилой дом", updated.Project.ObjectName);
        Assert.Equal("г. Екатеринбург, ул. Красина, 4", updated.Project.AddressText);
        Assert.Equal("Construction", updated.Project.WorkType);
    }

    [Fact]
    public async Task Patch_of_foreign_project_returns_404()
    {
        var owner = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(owner);

        using var created = await owner.PostAsync("/api/v1/projects", NewProject());
        var projectId = (await created.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json))!.Project.Id;

        var stranger = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(stranger);

        using var response = await stranger.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/projects/{projectId}",
            JsonContent.Create(new UpdateProjectHttpRequest(Name: "Перехват")));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Patch_of_archived_project_is_conflict()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var created = await session.PostAsync("/api/v1/projects", NewProject());
        var projectId = (await created.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json))!.Project.Id;

        using var archived = await session.PostAsync($"/api/v1/projects/{projectId}/archive", body: null);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/projects/{projectId}",
            JsonContent.Create(new UpdateProjectHttpRequest(Name: "Правка архива")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("PROJECT_ARCHIVED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Archive_and_unarchive_are_idempotent()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var created = await session.PostAsync("/api/v1/projects", NewProject());
        var projectId = (await created.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json))!.Project.Id;

        using var first = await session.PostAsync($"/api/v1/projects/{projectId}/archive", body: null);
        using var second = await session.PostAsync($"/api/v1/projects/{projectId}/archive", body: null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True((await second.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json))!.Project.IsArchived);

        using var restored = await session.PostAsync($"/api/v1/projects/{projectId}/unarchive", body: null);

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.False((await restored.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json))!.Project.IsArchived);
    }

    [Fact]
    public async Task Viewer_cannot_create_or_change_projects()
    {
        var admin = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(admin);

        using var created = await admin.PostAsync("/api/v1/projects", NewProject());
        var projectId = (await created.Content.ReadFromJsonAsync<ProjectDetailsHttpResponse>(Json))!.Project.Id;

        var invite = await admin.IssueInviteCodeAsync(OrganizationRole.Viewer);
        var viewer = await Session.StartAsync(Client);
        var email = $"viewer-{Guid.NewGuid():N}@example.ru";
        await viewer.AcceptInviteAsync(invite.Code, email);
        await viewer.LoginAsync(email);

        using var create = await viewer.PostAsync("/api/v1/projects", NewProject("Проект наблюдателя"));
        using var patch = await viewer.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/projects/{projectId}",
            JsonContent.Create(new UpdateProjectHttpRequest(Name: "Правка наблюдателя")));

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
    }

    private static async Task<long> RegisterAndLoginAsync(Session session)
    {
        var email = $"projects-card-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, "ООО Ромашка");
        await session.LoginAsync(email);

        return userId;
    }
}
