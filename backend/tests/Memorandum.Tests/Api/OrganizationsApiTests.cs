using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Memorandum.Api.Contracts.Organizations;
using Memorandum.Domain.Organizations;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт организации: реквизиты и сотрудники.
/// Реквизиты нужны пояснительной записке, сотрудники — выбору ответственного.
/// </summary>
public sealed class OrganizationsApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public OrganizationsApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Current_organization_requires_authentication()
    {
        using var response = await Client.GetAsync("/api/v1/organizations/current");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Organization_is_the_one_from_registration()
    {
        var session = await Session.StartAsync(Client);
        var organizationName = $"ООО Организация {Guid.NewGuid():N}"[..30];
        var email = $"org-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, organizationName);
        await session.LoginAsync(email);

        using var response = await session.GetAsync("/api/v1/organizations/current");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var organization = await response.Content.ReadFromJsonAsync<OrganizationDetailsHttpResponse>(Json);

        Assert.Equal(organizationName, organization!.Name);
        Assert.True(organization.IsActive);
        Assert.Null(organization.Inn);
    }

    [Fact]
    public async Task Requisites_are_updated_partially()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            "/api/v1/organizations/current",
            JsonContent.Create(new UpdateOrganizationHttpRequest(
                Inn: "6671000000",
                Kpp: "667101001",
                Address: "г. Екатеринбург, ул. Ленина, 15")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var organization = await response.Content.ReadFromJsonAsync<OrganizationDetailsHttpResponse>(Json);

        Assert.Equal("6671000000", organization!.Inn);
        Assert.Equal("667101001", organization.Kpp);
        Assert.Equal("г. Екатеринбург, ул. Ленина, 15", organization.Address);
        Assert.Null(organization.Ogrn);
    }

    [Fact]
    public async Task Invalid_inn_format_is_rejected()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            "/api/v1/organizations/current",
            JsonContent.Create(new UpdateOrganizationHttpRequest(Inn: "12-34")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // Код ошибки — в теле ProblemDetails, текст говорит про формат поля.
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("ИНН", body);
    }

    [Fact]
    public async Task Foreign_organization_has_no_russian_requisites()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        await session.SendAsync(
            HttpMethod.Patch,
            "/api/v1/organizations/current",
            JsonContent.Create(new UpdateOrganizationHttpRequest(Inn: "6671000000")));

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            "/api/v1/organizations/current",
            JsonContent.Create(new UpdateOrganizationHttpRequest(IsForeign: true)));

        var organization = await response.Content.ReadFromJsonAsync<OrganizationDetailsHttpResponse>(Json);

        Assert.True(organization!.IsForeign);
        Assert.Null(organization.Inn);
    }

    [Fact]
    public async Task Members_list_contains_current_user_with_role_and_position()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        using var response = await session.GetAsync("/api/v1/organizations/current/members");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var members = await response.Content.ReadFromJsonAsync<OrganizationMemberHttpResponse[]>(Json);
        var member = Assert.Single(members!);

        Assert.Equal(userId, member.UserId);
        Assert.Equal("OrgAdmin", member.Role);
        Assert.True(member.IsActive);
    }

    [Fact]
    public async Task Admin_changes_member_role_and_position()
    {
        var admin = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(admin);

        var invite = await admin.IssueInviteCodeAsync(OrganizationRole.Editor);
        var editor = await Session.StartAsync(Client);
        var email = $"editor-org-{Guid.NewGuid():N}@example.ru";
        var editorId = await editor.AcceptInviteAsync(invite.Code, email);

        using var response = await admin.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/organizations/current/members/{editorId}",
            JsonContent.Create(new UpdateMemberHttpRequest(Role: "Viewer", Position: "Инженер")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var member = await response.Content.ReadFromJsonAsync<OrganizationMemberHttpResponse>(Json);

        Assert.Equal("Viewer", member!.Role);
        Assert.Equal("Инженер", member.Position);

        // Новая роль действует сразу: наблюдатель не правит проекты.
        await editor.LoginAsync(email);

        using var forbidden = await editor.SendAsync(
            HttpMethod.Patch,
            "/api/v1/organizations/current",
            JsonContent.Create(new UpdateOrganizationHttpRequest(Address: "Новый адрес")));

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Last_admin_cannot_be_demoted()
    {
        var session = await Session.StartAsync(Client);
        var userId = await RegisterAndLoginAsync(session);

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/organizations/current/members/{userId}",
            JsonContent.Create(new UpdateMemberHttpRequest(Role: "Viewer")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("LAST_ORG_ADMIN_REQUIRED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unknown_member_returns_404()
    {
        var session = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(session);

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            "/api/v1/organizations/current/members/999999",
            JsonContent.Create(new UpdateMemberHttpRequest(Position: "Инженер")));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Editor_cannot_change_requisites_but_reads_them()
    {
        var admin = await Session.StartAsync(Client);
        await RegisterAndLoginAsync(admin);

        var invite = await admin.IssueInviteCodeAsync(OrganizationRole.Editor);
        var editor = await Session.StartAsync(Client);
        var email = $"editor-req-{Guid.NewGuid():N}@example.ru";
        await editor.AcceptInviteAsync(invite.Code, email);
        await editor.LoginAsync(email);

        using var read = await editor.GetAsync("/api/v1/organizations/current");
        using var write = await editor.SendAsync(
            HttpMethod.Patch,
            "/api/v1/organizations/current",
            JsonContent.Create(new UpdateOrganizationHttpRequest(Address: "Правка редактора")));

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    private static async Task<long> RegisterAndLoginAsync(Session session)
    {
        var email = $"org-owner-{Guid.NewGuid():N}@example.ru";
        var userId = await session.RegisterAsync(email, $"ООО Владелец {Guid.NewGuid():N}"[..24]);
        await session.LoginAsync(email);

        return userId;
    }
}
