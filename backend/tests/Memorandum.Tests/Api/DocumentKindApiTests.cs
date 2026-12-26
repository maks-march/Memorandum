using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Memorandum.Api.Contracts.Admin;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Organizations;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Api.Contracts.Schemas;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// Вид документа как измерение схемы: выбор версии по виду, разделы из манифеста,
/// адресация раздела кодом и админские перечни.
/// </summary>
public sealed class DocumentKindApiTests : IClassFixture<ApiFixture>
{
    private const string NoteCode = "02.31";
    private const string ConclusionCode = "02.32";

    /// <summary>Раздел заключения экспертизы, которого нет среди разделов ПЗ.</summary>
    private const string ConclusionSection = "conclusion_result";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public DocumentKindApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Unknown_kind_in_filter_is_bad_request()
    {
        var (session, _) = await SignInAsync();

        // Вид — произвольная строка администратора, но форма кода проверяется:
        // «treaty» — верный код, а с пробелом и кириллицей — уже ошибка ввода.
        using var malformed = await session.GetAsync("/api/v1/schema-versions?kind=" + Uri.EscapeDataString("Экспертное заключение"));
        using var valid = await session.GetAsync("/api/v1/schema-versions?kind=treaty");

        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Contains("INVALID_FORMAT", await malformed.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task Kind_filter_returns_own_versions_with_kind_fields()
    {
        await PrepareTestDataAsync();
        // [fix(backend-ci)] ConclusionCode в PrepareTestDataAsync помечена isPublic=false, поэтому после включения
        // фильтрации приватных схем её видит только администратор сервиса.
        var (session, _) = await SignInServiceAdminAsync();

        using var notes = await session.GetAsync("/api/v1/schema-versions?kind=explanatory-note");
        using var conclusions = await session.GetAsync("/api/v1/schema-versions?kind=conclusion");

        var noteVersions = await notes.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);
        var conclusionVersions = await conclusions.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);

        Assert.Contains(noteVersions!, version => version.Code == NoteCode && version.Kind == "explanatory-note");
        Assert.DoesNotContain(noteVersions!, version => version.Code == ConclusionCode);

        Assert.Contains(conclusionVersions!, version => version.Code == ConclusionCode);
        Assert.Equal("Заключение экспертизы", conclusionVersions!.Single(version => version.Code == ConclusionCode).KindTitle);
        Assert.DoesNotContain(conclusionVersions!, version => version.Code == NoteCode);
    }

    [Fact]
    public async Task Old_client_without_kind_sees_all_kinds()
    {
        await PrepareTestDataAsync();
        // [fix(backend-ci)] ConclusionCode помечена isPublic=false — используем администратора сервиса.
        var (session, _) = await SignInServiceAdminAsync();

        using var response = await session.GetAsync("/api/v1/schema-versions");

        var versions = await response.Content.ReadFromJsonAsync<SchemaVersionHttpResponse[]>(Json);

        Assert.Contains(versions!, version => version.Code == NoteCode);
        Assert.Contains(versions!, version => version.Code == ConclusionCode);
    }

    [Fact]
    public async Task Sections_come_from_manifest_of_the_kind()
    {
        await PrepareTestDataAsync();
        // [fix(backend-ci)] ConclusionCode помечена isPublic=false — используем администратора сервиса.
        var (session, _) = await SignInServiceAdminAsync();

        using var response = await session.GetAsync($"/api/v1/schema-versions/{ConclusionCode}/sections?kind=conclusion");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var sections = await response.Content.ReadFromJsonAsync<SchemaSectionHttpResponse[]>(Json);

        // Разделы заключения объявлены манифестом: раздела ПЗ «ТЭП» среди них нет.
        Assert.Equal([ConclusionSection], sections!.Select(section => section.Code));
        Assert.Equal("Результат экспертизы", sections![0].Title);
    }

    [Fact]
    public async Task Version_without_sections_keeps_explanatory_note_sections()
    {
        await PrepareTestDataAsync();
        var (session, _) = await SignInAsync();

        using var response = await session.GetAsync($"/api/v1/schema-versions/{NoteCode}/sections");

        var sections = await response.Content.ReadFromJsonAsync<SchemaSectionHttpResponse[]>(Json);

        Assert.Equal(10, sections!.Length);
        Assert.Contains(sections, section => section.Code == "tep");
    }

    [Fact]
    public async Task Section_outside_manifest_is_rejected()
    {
        var (session, documentId, _) = await CreateDocumentAsync(DocumentKinds.Conclusion);

        using var response = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("{}")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("SECTION_NOT_FOUND", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Section_from_manifest_is_saved()
    {
        var (session, documentId, _) = await CreateDocumentAsync(DocumentKinds.Conclusion);

        using var response = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/{ConclusionSection}",
            JsonContent.Create(new FillSectionHttpRequest("""{"result":"positive"}""")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var section = await response.Content.ReadFromJsonAsync<DocumentSectionHttpResponse>(Json);

        Assert.Equal(ConclusionSection, section!.Code);
        Assert.Equal("Результат экспертизы", section.Title);
        Assert.True(section.Filled);
    }

    [Fact]
    public async Task Document_list_reports_kind_of_document()
    {
        var (session, _, projectId) = await CreateDocumentAsync(DocumentKinds.Conclusion);

        using var response = await session.GetAsync($"/api/v1/documents?projectId={projectId}");

        var page = await response.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);
        var item = page!.Items.Single(document => document.Title.StartsWith("Заключение", StringComparison.Ordinal));

        Assert.Equal("conclusion", item.Kind);
        Assert.Equal("Заключение экспертизы", item.KindTitle);
    }

    [Fact]
    public async Task Admin_lists_require_service_admin()
    {
        var (session, _) = await SignInAsync();

        using var schemas = await session.GetAsync("/api/v1/admin/schema-versions");
        using var documents = await session.GetAsync("/api/v1/admin/documents");
        using var organizations = await session.GetAsync("/api/v1/admin/organizations");

        Assert.Equal(HttpStatusCode.Forbidden, schemas.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, documents.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, organizations.StatusCode);
    }

    [Fact]
    public async Task Admin_documents_report_kind_and_filters_by_it()
    {
        var (session, userId) = await SignInAsync();
        await PrepareTestDataAsync();
        await CreateServiceAdminDocumentAsync(session, userId);

        using var all = await session.GetAsync("/api/v1/admin/documents?kind=conclusion");
        using var unknown = await session.GetAsync("/api/v1/admin/documents?kind=" + Uri.EscapeDataString("Вид документа"));

        var page = await all.Content.ReadFromJsonAsync<AdminDocumentPageHttpResponse>(Json);

        Assert.Contains(page!.Items, document => document.Kind == "conclusion");
        Assert.All(page.Items, document => Assert.Equal("conclusion", document.Kind));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task Admin_organizations_come_with_counters()
    {
        var (session, userId) = await SignInAsync();
        await CreateServiceAdminDocumentAsync(session, userId);

        using var response = await session.GetAsync("/api/v1/admin/organizations");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var organizations = await response.Content.ReadFromJsonAsync<AdminOrganizationHttpResponse[]>(Json);

        Assert.NotEmpty(organizations!);
        Assert.All(organizations!, organization => Assert.True(organization.MembersCount >= 1));
    }

    [Fact]
    public async Task Admin_schema_versions_include_hidden_and_documents_count()
    {
        var (session, userId) = await SignInAsync();
        await PrepareTestDataAsync();
        await CreateServiceAdminDocumentAsync(session, userId);

        using var response = await session.GetAsync("/api/v1/admin/schema-versions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var versions = await response.Content.ReadFromJsonAsync<AdminSchemaVersionHttpResponse[]>(Json);
        var conclusion = versions!.Single(version => version.Code == ConclusionCode);

        Assert.Equal("conclusion", conclusion.Kind);
        Assert.False(conclusion.IsPublic);
        Assert.True(conclusion.DocumentsCount >= 1);
    }

    [Fact]
    public async Task Member_removal_by_org_admin_deactivates_membership()
    {
        var (admin, _) = await SignInAsync();
        var invite = await admin.IssueInviteCodeAsync();
        var email = $"member-{Guid.NewGuid():N}@example.ru";

        var member = await Session.StartAsync(Client);
        var memberId = await member.AcceptInviteAsync(invite.Code, email);
        await member.LoginAsync(email);

        using var response = await admin.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/organizations/current/members/{memberId}",
            content: null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        using var members = await admin.GetAsync("/api/v1/organizations/current/members");
        var list = await members.Content.ReadFromJsonAsync<OrganizationMemberHttpResponse[]>(Json);

        Assert.DoesNotContain(list!, item => item.UserId == memberId);
    }

    [Fact]
    public async Task Editor_cannot_remove_members()
    {
        var (admin, _) = await SignInAsync();
        var invite = await admin.IssueInviteCodeAsync();
        var owner = await Session.StartAsync(Client);
        var ownerId = await owner.RegisterAsync($"owner-{Guid.NewGuid():N}@example.ru", "ООО Чужое");

        var editor = await Session.StartAsync(Client);
        var email = $"editor-{Guid.NewGuid():N}@example.ru";
        await editor.AcceptInviteAsync(invite.Code, email);
        await editor.LoginAsync(email);

        using var response = await editor.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/organizations/current/members/{ownerId}",
            content: null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Kinds_endpoint_lists_only_kinds_with_active_versions()
    {
        await PrepareTestDataAsync();
        // [fix(audit-2026-12-26-v2)] ConclusionCode скрыта от организаций (isPublic = false),
        // поэтому проверяем: администратору сервиса видны оба вида, а обычному пользователю — только публичный.
        var (regularSession, _) = await SignInAsync();
        using var regularResp = await regularSession.GetAsync("/api/v1/document-kinds");
        Assert.Equal(HttpStatusCode.OK, regularResp.StatusCode);
        var regularKinds = await regularResp.Content.ReadFromJsonAsync<DocumentKindHttpResponse[]>(Json);
        Assert.DoesNotContain(regularKinds!, kind => kind.Code == "conclusion");

        var (session, _) = await SignInServiceAdminAsync();

        using var response = await session.GetAsync("/api/v1/document-kinds");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var kinds = await response.Content.ReadFromJsonAsync<DocumentKindHttpResponse[]>(Json);

        Assert.NotNull(kinds);

        // Встроенные виды первыми: у них название из домена, у загруженных — из версии.
        var note = Assert.Single(kinds!, kind => kind.Code == "explanatory-note");
        var conclusion = Assert.Single(kinds!, kind => kind.Code == "conclusion");

        Assert.Equal("Пояснительная записка", note.Title);
        Assert.Equal("Заключение экспертизы", conclusion.Title);
        Assert.True(
            Array.FindIndex(kinds, kind => kind.Code == "explanatory-note")
            < Array.FindIndex(kinds, kind => kind.Code == "conclusion"));
    }

    [Fact]
    public async Task Version_details_report_kind_and_title()
    {
        var (session, userId) = await SignInAsync();
        await PrepareTestDataAsync();
        await CreateServiceAdminDocumentAsync(session, userId);

        using var response = await session.GetAsync($"/api/v1/schema-versions/{ConclusionCode}/manifest?kind=conclusion");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Название вида есть и в карточке версии админки: у загруженного вида оно своё.
        using var versions = await session.GetAsync("/api/v1/admin/schema-versions");
        var list = await versions.Content.ReadFromJsonAsync<AdminSchemaVersionHttpResponse[]>(Json);

        var conclusion = list!.Single(version => version.Code == ConclusionCode);

        Assert.Equal("conclusion", conclusion.Kind);
        Assert.Equal("Заключение экспертизы", conclusion.KindTitle);
    }

    /// <summary>Сеанс вошедшего пользователя и его идентификатор: роль выдаётся по нему.</summary>
    private async Task<(Session Session, long UserId)> SignInAsync()
    {
        var session = await Session.StartAsync(Client);
        var email = $"kinds-{Guid.NewGuid():N}@example.ru";

        var userId = await session.RegisterAsync(email, "ООО Виды документов");
        await session.LoginAsync(email);

        return (session, userId);
    }

    // [fix(backend-ci)] Вспомогательный вход администратора сервиса для тестов с приватной версией ConclusionCode.
    private async Task<(Session Session, long UserId)> SignInServiceAdminAsync()
    {
        var (session, userId) = await SignInAsync();
        await using var context = _fixture.NewContext();
        var user = await context.Users.SingleAsync(item => item.Id == userId);
        user.SetServiceAdmin(true, DateTime.UtcNow, "test");
        await context.SaveChangesAsync();
        return (session, userId);
    }

    /// <summary>Созданный документ вида: сеанс, идентификаторы документа и проекта.</summary>
    private async Task<(Session Session, long DocumentId, long ProjectId)> CreateDocumentAsync(string kind)
    {
        await PrepareTestDataAsync();

        // [fix(audit-2026-12-26-v2)] Приватная схема ConclusionCode (isPublic = false) доступна только администратору сервиса.
        var (session, _) = kind == DocumentKinds.Conclusion
            ? await SignInServiceAdminAsync()
            : await SignInAsync();

        var projectId = await CreateProjectAsync(session);

        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new
            {
                title = kind == DocumentKinds.Conclusion
                    ? $"Заключение {Guid.NewGuid():N}"
                    : $"Записка {Guid.NewGuid():N}",
                schemaCode = kind == DocumentKinds.Conclusion ? ConclusionCode : NoteCode,
                kind = kind,
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var document = await response.Content.ReadFromJsonAsync<DocumentHttpResponse>(Json);

        return (session, document!.Id, projectId);
    }

    /// <summary>Сеанс становится администратором сервиса, документ создаётся в его организации.</summary>
    private async Task<long> CreateServiceAdminDocumentAsync(Session session, long userId)
    {
        await using (var context = _fixture.NewContext())
        {
            var user = await context.Users.SingleAsync(item => item.Id == userId);
            user.SetServiceAdmin(true, DateTime.UtcNow, "test");
            await context.SaveChangesAsync();
        }

        var projectId = await CreateProjectAsync(session);

        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new
            {
                title = $"Заключение {Guid.NewGuid():N}",
                schemaCode = ConclusionCode,
                kind = DocumentKinds.Conclusion,
            });

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Документ не создан: {raw}");

        return JsonSerializer.Deserialize<DocumentHttpResponse>(raw, Json)!.Id;
    }

    private static async Task<long> CreateProjectAsync(Session session)
    {
        // Тело — анонимный объект: DTO контракта несёт служебные свойства форм.
        using var response = await session.PostAsync(
            "/api/v1/projects",
            new
            {
                name = $"Виды {Guid.NewGuid():N}"[..20],
                objectName = "Многоквартирный жилой дом",
                workType = "Construction",
                objectKind = "NonIndustrial",
                addressText = "г. Екатеринбург, ул. Ленина, 15",
            });

        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Проект не создан: {raw}");

        return JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(raw, Json)!.Project.Id;
    }

    /// <summary>
    /// Две версии: пояснительная записка без разделов в манифесте и заключение
    /// с одним разделом манифеста, скрытое от организаций.
    /// </summary>
    private async Task PrepareTestDataAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(version => version.Code == ConclusionCode))
            return;

        var now = DateTime.UtcNow;

        var note = SchemaVersion.Register(DocumentKinds.Default, "Пояснительная записка", NoteCode, "Редакция 02.31", now, now, "test");
        note.MarkCompiled(
            "main.xsd",
            "urn:note",
            [SchemaField.Define("tep.area", "tep", "Площадь", FieldKind.Number, required: true, sortOrder: 1)],
            now,
            "test");

        var conclusion = SchemaVersion.Register(DocumentKinds.Conclusion, "Заключение экспертизы", ConclusionCode, "Редакция 02.32", now, now, "test");
        conclusion.MarkCompiled(
            "main.xsd",
            "urn:conclusion",
            [
                SchemaField.Define(
                    "conclusion_result.result",
                    ConclusionSection,
                    "Результат",
                    FieldKind.String,
                    required: false,
                    sortOrder: 1),
            ],
            now,
            "test",
            sections: [SchemaSection.Define(ConclusionSection, "Результат экспертизы", 1)]);

        context.SchemaVersions.Add(note);
        context.SchemaVersions.Add(conclusion);
        await context.SaveChangesAsync();

        // Скрытая версия: админский перечень обязан её показать, публичный — нет.
        conclusion.Describe(null, null, isPublic: false, now, "test");
        await context.SaveChangesAsync();
    }
}
