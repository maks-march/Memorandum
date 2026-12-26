using Memorandum.Domain.Documents;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Schemas;
using Microsoft.EntityFrameworkCore;
using Memorandum.Tests.Infrastructure;

namespace Memorandum.Tests.Infrastructure.Api;

/// <summary>
/// HTTP-контракт редактора: карточка, правка, разделы, прогресс, участники, версии.
/// Документы создаются через API — так тест видит ровно то, что доступно клиенту.
/// </summary>
public sealed class DocumentEditorApiTests : IClassFixture<ApiFixture>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFixture _fixture;

    public DocumentEditorApiTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.Client;

    [Fact]
    public async Task Card_returns_object_snapshot_sections_and_completion()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var card = await response.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);

        Assert.Equal(documentId, card!.Document.Id);
        Assert.Equal("draft", card.Document.Status);
        Assert.Equal("Многоквартирный жилой дом", card.Object.ObjectName);
        Assert.Equal("Construction", card.Object.WorkType);
        Assert.Equal(10, card.Sections.Count);
        Assert.False(card.CanDownloadXml);
        Assert.Equal(0, card.Completion.Percent);
        Assert.Equal(10, card.Completion.Sections.Count);
    }

    [Fact]
    public async Task Section_save_keeps_other_sections_and_changes_progress()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var saved = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200"}""")));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var section = await saved.Content.ReadFromJsonAsync<DocumentSectionHttpResponse>(Json);

        Assert.Equal("tep", section!.Code);
        Assert.True(section.Filled);

        using var completion = await session.GetAsync($"/api/v1/documents/{documentId}/completion");
        var progress = await completion.Content.ReadFromJsonAsync<DocumentCompletionHttpResponse>(Json);

        Assert.True(progress!.Percent > 0);
        Assert.Equal(1, progress.Sections.Single(item => item.Code == "tep").Filled);

        // Соседние разделы не затёрты: сохранялся только ТЭП.
        using var objectSection = await session.GetAsync($"/api/v1/documents/{documentId}/sections");
        var sections = await objectSection.Content.ReadFromJsonAsync<DocumentSectionHttpResponse[]>(Json);

        Assert.False(sections!.Single(item => item.Code == "object").Filled);
    }

    [Fact]
    public async Task Section_save_with_empty_body_clears_it()
    {
        var (session, documentId) = await CreateDocumentAsync();

        await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/basis",
            JsonContent.Create(new FillSectionHttpRequest("""{"documents":["Задание"]}""")));

        using var cleared = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/basis",
            JsonContent.Create(new FillSectionHttpRequest(null)));

        var section = await cleared.Content.ReadFromJsonAsync<DocumentSectionHttpResponse>(Json);

        Assert.False(section!.Filled);
        Assert.Null(section.DataJson);
    }

    [Fact]
    public async Task Unknown_section_is_validation_error()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/unknown",
            JsonContent.Create(new FillSectionHttpRequest("{}")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("SECTION_NOT_FOUND", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Invalid_json_in_section_is_rejected()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("{ это не json")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Содержимое раздела", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Patch_renames_document_and_checks_duplicates()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var renamed = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}",
            JsonContent.Create(new UpdateDocumentHttpRequest(Title: "Записка — ред. 2")));

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var card = await renamed.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);
        Assert.Equal("Записка — ред. 2", card!.Document.Title);

        // Второй документ с тем же заголовком в проекте — конфликт.
        var projectId = card.Document.ProjectId;

        using var duplicate = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}",
            JsonContent.Create(new UpdateDocumentHttpRequest(Title: "Записка")));

        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);

        using var second = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = "Записка — ред. 2", schemaCode = "01.07" });
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        var secondId = (await second.Content.ReadFromJsonAsync<DocumentHttpResponse>(Json))!.Id;

        using var conflict = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{secondId}",
            JsonContent.Create(new UpdateDocumentHttpRequest(Title: "Записка")));

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Contains("DOCUMENT_TITLE_DUPLICATE", await conflict.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Versions_are_created_listed_and_restored()
    {
        var (session, documentId) = await CreateDocumentAsync();

        // Содержимое первой редакции.
        await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200"}""")));

        using var created = await session.PostAsync(
            $"/api/v1/documents/{documentId}/versions",
            new CreateVersionHttpRequest("Первая редакция"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var version = await created.Content.ReadFromJsonAsync<DocumentVersionHttpResponse>(Json);
        Assert.Equal(1, version!.Number);
        Assert.False(version.IsAuto);
        Assert.Equal("Первая редакция", version.Comment);
        Assert.Equal("01.07", version.SchemaCode);
        Assert.True(version.IsCurrent);

        // Правка после снапшота.
        await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1500"}""")));

        using var list = await session.GetAsync($"/api/v1/documents/{documentId}/versions");
        var versions = await list.Content.ReadFromJsonAsync<DocumentVersionHttpResponse[]>(Json);
        Assert.Equal(1, Assert.Single(versions!).Number);

        using var restored = await session.PostAsync(
            $"/api/v1/documents/{documentId}/versions/1/restore",
            new RestoreVersionRequest(1));

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        var card = await restored.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);
        Assert.Contains("1200", card!.Sections.Single(item => item.Code == "tep").DataJson);

        // [fix(versions-schema-xsd)] Переключение на версию не создаёт лишних автоснапшотов в истории.
        using var after = await session.GetAsync($"/api/v1/documents/{documentId}/versions");
        var all = await after.Content.ReadFromJsonAsync<DocumentVersionHttpResponse[]>(Json);

        var only = Assert.Single(all!);
        Assert.Equal(1, only.Number);
        Assert.True(only.IsCurrent);
        Assert.Equal("01.07", only.SchemaCode);

        // Обновление текущей версии на месте через PUT /versions/{number}
        await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1850"}""")));

        using var updated = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/versions/1",
            JsonContent.Create(new UpdateVersionHttpRequest("Первая редакция (обновлена)")));

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var updatedVer = await updated.Content.ReadFromJsonAsync<DocumentVersionHttpResponse>(Json);
        Assert.Equal(1, updatedVer!.Number);
        Assert.Equal("Первая редакция (обновлена)", updatedVer.Comment);
        Assert.True(updatedVer.IsCurrent);

        using var snap = await session.GetAsync($"/api/v1/documents/{documentId}/versions/1");
        var snapDto = await snap.Content.ReadFromJsonAsync<DocumentVersionDetailsHttpResponse>(Json);
        Assert.Contains("1850", snapDto!.DataJson);
        Assert.DoesNotContain("__meta", snapDto.DataJson);
    }

    [Fact]
    public async Task Patch_document_switches_schema_and_versions_preserve_their_schema()
    {
        // Регистрируем вторую активную версию схемы для проверки переключения.
        await using (var db = _fixture.NewContext())
        {
            if (!await db.SchemaVersions.AnyAsync(s => s.Kind == DocumentKinds.Default && s.Code == "01.08"))
            {
                var alt = SchemaVersion.Register(
                    DocumentKinds.Default,
                    "Пояснительная записка",
                    "01.08",
                    "Редакция 01.08",
                    DateTime.UtcNow,
                    DateTime.UtcNow);
                db.SchemaVersions.Add(alt);
                await db.SaveChangesAsync();
            }
        }

        var (session, documentId) = await CreateDocumentAsync();

        // Сохраняем ред. 1 под схемой 01.07
        using var v1Resp = await session.PostAsync(
            $"/api/v1/documents/{documentId}/versions",
            new CreateVersionHttpRequest("На схеме 01.07"));
        Assert.Equal(HttpStatusCode.Created, v1Resp.StatusCode);

        // Меняем схему документа на 01.08 через PATCH /api/v1/documents/{id}
        using var patchResp = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}",
            JsonContent.Create(new UpdateDocumentHttpRequest(SchemaCode: "01.08")));
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
        var switched = await patchResp.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);
        Assert.Equal("01.08", switched!.Document.SchemaCode);

        // Сохраняем ред. 2 под схемой 01.08
        using var v2Resp = await session.PostAsync(
            $"/api/v1/documents/{documentId}/versions",
            new CreateVersionHttpRequest("На схеме 01.08"));
        Assert.Equal(HttpStatusCode.Created, v2Resp.StatusCode);

        // В истории каждая версия помнит свою схему, а текущая — ред. 2
        using var listResp = await session.GetAsync($"/api/v1/documents/{documentId}/versions");
        var list = await listResp.Content.ReadFromJsonAsync<DocumentVersionHttpResponse[]>(Json);
        Assert.Equal(2, list!.Length);
        Assert.Equal("01.08", list.Single(v => v.Number == 2).SchemaCode);
        Assert.True(list.Single(v => v.Number == 2).IsCurrent);
        Assert.Equal("01.07", list.Single(v => v.Number == 1).SchemaCode);
        Assert.False(list.Single(v => v.Number == 1).IsCurrent);

        // Переключение на ред. 1 возвращает документу схему 01.07 без создания ред. 3
        using var restoreResp = await session.PostAsync(
            $"/api/v1/documents/{documentId}/versions/1/restore",
            new RestoreVersionRequest(1));
        Assert.Equal(HttpStatusCode.OK, restoreResp.StatusCode);
        var restoredCard = await restoreResp.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);
        Assert.Equal("01.07", restoredCard!.Document.SchemaCode);

        using var afterListResp = await session.GetAsync($"/api/v1/documents/{documentId}/versions");
        var afterList = await afterListResp.Content.ReadFromJsonAsync<DocumentVersionHttpResponse[]>(Json);
        Assert.Equal(2, afterList!.Length);
        Assert.True(afterList.Single(v => v.Number == 1).IsCurrent);
        Assert.False(afterList.Single(v => v.Number == 2).IsCurrent);
    }

    [Fact]
    public async Task Version_diff_and_import_history_routes_work_for_owned_document()
    {
        var (session, documentId) = await CreateDocumentAsync();
        await session.SendAsync(HttpMethod.Put, $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200"}""")));
        using var first = await session.PostAsync($"/api/v1/documents/{documentId}/versions", new CreateVersionHttpRequest("one"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        await session.SendAsync(HttpMethod.Put, $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1500"}""")));
        using var second = await session.PostAsync($"/api/v1/documents/{documentId}/versions", new CreateVersionHttpRequest("two"));
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        using var diff = await session.GetAsync($"/api/v1/documents/{documentId}/versions/diff?from=1&to=2");
        Assert.Equal(HttpStatusCode.OK, diff.StatusCode);
        var changes = await diff.Content.ReadFromJsonAsync<JsonElement[]>(Json);
        Assert.Contains(changes!, change => change.GetProperty("fieldId").GetString() == "tep.area"
            && change.GetProperty("state").GetString() == "changed");

        using var imports = await session.GetAsync($"/api/v1/documents/{documentId}/imports");
        Assert.Equal(HttpStatusCode.OK, imports.StatusCode);
        Assert.Empty(await imports.Content.ReadFromJsonAsync<JsonElement[]>(Json) ?? []);
    }

    [Fact]
    public async Task Import_history_returns_original_xml_for_the_same_document()
    {
        var (session, documentId) = await CreateDocumentAsync();
        var original = System.Text.Encoding.UTF8.GetBytes("<Документ />");
        long importId;
        await using (var context = _fixture.NewContext())
        {
            var document = await context.Documents.SingleAsync(item => item.Id == documentId);
            var import = document.RecordImport(ImportStatus.Success, "original.xml", "01.07", 1,
                DateTime.UtcNow, originalFile: original, createdBy: "test");
            await context.SaveChangesAsync();
            importId = import.Id;
        }

        using var list = await session.GetAsync($"/api/v1/documents/{documentId}/imports");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("original.xml", await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var file = await session.GetAsync($"/api/v1/documents/{documentId}/imports/{importId}/original");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(original, await file.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Missing_version_returns_404()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}/versions/99");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Participants_list_is_empty_for_new_document()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}/participants");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<DocumentParticipantHttpResponse[]>(Json))!);
    }

    [Fact]
    public async Task Archived_document_cannot_be_edited()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var archived = await session.PostAsync($"/api/v1/documents/{documentId}/archive", body: null);
        archived.EnsureSuccessStatusCode();

        using var patch = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}",
            JsonContent.Create(new UpdateDocumentHttpRequest(Title: "Правка архива")));

        using var section = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("{}")));

        Assert.Equal(HttpStatusCode.Conflict, patch.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, section.StatusCode);
        Assert.Contains("DOCUMENT_ARCHIVED", await section.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Viewer_reads_card_but_cannot_edit()
    {
        var (admin, documentId) = await CreateDocumentAsync();

        var invite = await admin.IssueInviteCodeAsync(OrganizationRole.Viewer);
        var viewer = await Session.StartAsync(Client);
        var email = $"viewer-doc-{Guid.NewGuid():N}@example.ru";
        await viewer.AcceptInviteAsync(invite.Code, email);
        await viewer.LoginAsync(email);

        using var card = await viewer.GetAsync($"/api/v1/documents/{documentId}");
        using var patch = await viewer.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}",
            JsonContent.Create(new UpdateDocumentHttpRequest(Title: "Правка наблюдателя")));

        Assert.Equal(HttpStatusCode.OK, card.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
    }

    [Fact]
    public async Task Foreign_document_is_hidden_behind_404()
    {
        var (owner, documentId) = await CreateDocumentAsync();
        Assert.NotNull(owner);

        var stranger = await Session.StartAsync(Client);
        var email = $"stranger-doc-{Guid.NewGuid():N}@example.ru";
        await stranger.RegisterAsync(email, "ООО Чужое");
        await stranger.LoginAsync(email);

        using var card = await stranger.GetAsync($"/api/v1/documents/{documentId}");
        using var sections = await stranger.GetAsync($"/api/v1/documents/{documentId}/sections");

        Assert.Equal(HttpStatusCode.NotFound, card.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, sections.StatusCode);
    }

    [Fact]
    public async Task Delete_hides_document_and_restore_brings_it_back()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var deleted = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/documents/{documentId}",
            content: null);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        // Документа нет в списке и карточка не находится.
        using var list = await session.GetAsync("/api/v1/documents");
        var page = await list.Content.ReadFromJsonAsync<PagedHttpResponse<DocumentHttpResponse>>(Json);
        Assert.DoesNotContain(page!.Items, item => item.Id == documentId);

        using var card = await session.GetAsync($"/api/v1/documents/{documentId}");
        Assert.Equal(HttpStatusCode.NotFound, card.StatusCode);

        using var restored = await session.PostAsync($"/api/v1/documents/{documentId}/restore", body: null);
        Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);

        using var after = await session.GetAsync($"/api/v1/documents/{documentId}");
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task Delete_is_idempotent()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var first = await session.SendAsync(HttpMethod.Delete, $"/api/v1/documents/{documentId}", content: null);
        using var second = await session.SendAsync(HttpMethod.Delete, $"/api/v1/documents/{documentId}", content: null);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    }

    [Fact]
    public async Task Checks_history_is_empty_for_new_document()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}/checks");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse[]>(Json))!);
    }

    [Fact]
    public async Task Validate_without_required_field_returns_errors_and_marks_document()
    {
        var (session, documentId) = await CreateDocumentAsync();

        // В каталоге схемы обязательна только площадь: без неё проверка не проходит.
        using var response = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        Assert.False(check!.Ok);
        Assert.Equal(1, check.Counts.Errors);

        // Errors — все замечания проверки: у раздела без каталога это предупреждение.
        var error = Assert.Single(check.Errors.Where(issue => issue.Severity == "Error").ToArray());

        Assert.Equal("required_missing", error.Code);
        Assert.Equal("tep.area", error.FieldId);
        Assert.Equal("tep", error.Section);
        Assert.NotEqual(default, check.CheckedAt);

        using var card = await session.GetAsync($"/api/v1/documents/{documentId}");

        var details = await card.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);

        Assert.Equal("has_errors", details!.Document.Status);
        Assert.False(details.CanDownloadXml);
    }

    [Fact]
    public async Task Validate_with_filled_catalog_passes_and_allows_xml()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200,5"}""")));
        filled.EnsureSuccessStatusCode();

        using var response = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        Assert.True(
            check!.Ok,
            string.Join("; ", check.Errors.Select(issue => $"{issue.Code}: {issue.Message}")));
        Assert.Equal(0, check.Counts.Errors);
        Assert.Equal(9, check.Counts.Warnings);
        Assert.All(check.Errors, issue => Assert.Equal("PARTIAL_CHECK", issue.Code));

        using var card = await session.GetAsync($"/api/v1/documents/{documentId}");

        var details = await card.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);

        Assert.Equal("verified", details!.Document.Status);
        Assert.True(details.CanDownloadXml);
    }

    [Fact]
    public async Task Validate_rejects_wrong_number_in_catalog_field()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"много"}""")));
        filled.EnsureSuccessStatusCode();

        using var response = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);

        var check = await response.Content.ReadFromJsonAsync<DocumentCheckHttpResponse>(Json);

        Assert.False(check!.Ok);
        Assert.Equal(1, check.Counts.Errors);
        var error = Assert.Single(check.Errors.Where(issue => issue.Severity == "Error").ToArray());

        Assert.Equal("kind_invalid", error.Code);
        // Замечание приходит из контура полей с адресом поля и путём в XML.
        Assert.Equal("fields", error.Contour);
        Assert.Equal("/Документ/ТЭП/Площадь", error.XmlPath);
    }

    [Fact]
    public async Task Validate_writes_history_and_opening_document_resets_status()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var first = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);
        first.EnsureSuccessStatusCode();

        using var history = await session.GetAsync($"/api/v1/documents/{documentId}/checks");
        var checks = await history.Content.ReadFromJsonAsync<DocumentCheckHttpResponse[]>(Json);

        Assert.Single(checks!);

        using var edit = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200"}""")));
        edit.EnsureSuccessStatusCode();

        // Правка содержимого снимает результат проверки: XML по устаревшим данным не выгружается.
        using var card = await session.GetAsync($"/api/v1/documents/{documentId}");
        var details = await card.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);

        Assert.Equal("draft", details!.Document.Status);
        Assert.False(details.CanDownloadXml);
    }

    [Fact]
    public async Task Archived_document_cannot_be_validated()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var archived = await session.PostAsync($"/api/v1/documents/{documentId}/archive", body: null);
        archived.EnsureSuccessStatusCode();

        using var response = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("DOCUMENT_ARCHIVED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Viewer_cannot_validate_document()
    {
        var (admin, documentId) = await CreateDocumentAsync();

        var invite = await admin.IssueInviteCodeAsync(OrganizationRole.Viewer);
        var viewer = await Session.StartAsync(Client);
        var email = $"viewer-validate-{Guid.NewGuid():N}@example.ru";
        await viewer.AcceptInviteAsync(invite.Code, email);
        await viewer.LoginAsync(email);

        using var response = await viewer.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Xml_is_saved_from_successful_check_and_returned_as_file()
    {
        var (session, documentId) = await CreateDocumentAsync();

        await FillAndValidateAsync(session, documentId);

        using var saved = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        var raw = await saved.Content.ReadAsStringAsync();
        Assert.True(
            saved.StatusCode == HttpStatusCode.Created,
            $"XML не сохранён ({(int)saved.StatusCode}): {raw}");

        var artifact = JsonSerializer.Deserialize<DocumentXmlArtifactHttpResponse>(raw, Json)!;

        Assert.Equal(64, artifact.Sha256.Length);
        Assert.True(artifact.SizeBytes > 0);
        Assert.EndsWith(".xml", artifact.FileName);

        using var file = await session.GetAsync($"/api/v1/documents/{documentId}/xml/download");

        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("application/xml", file.Content.Headers.ContentType?.MediaType);
        // Кириллица в имени файла передаётся в filename*: ASCII-вариант ASP.NET заменяет на «_».
        Assert.Equal(
            artifact.FileName,
            Uri.UnescapeDataString(file.Content.Headers.ContentDisposition!.FileNameStar ?? string.Empty));

        var xml = await file.Content.ReadAsStringAsync();

        Assert.Contains("Документ", xml);
        Assert.Contains("1200.5", xml);
        Assert.Equal(artifact.SizeBytes, System.Text.Encoding.UTF8.GetByteCount(xml));
    }

    [Fact]
    public async Task Saved_xml_is_not_duplicated_on_repeat()
    {
        var (session, documentId) = await CreateDocumentAsync();

        await FillAndValidateAsync(session, documentId);

        using var first = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);
        using var second = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        var firstArtifact = await first.Content.ReadFromJsonAsync<DocumentXmlArtifactHttpResponse>(Json);
        var secondArtifact = await second.Content.ReadFromJsonAsync<DocumentXmlArtifactHttpResponse>(Json);

        Assert.Equal(firstArtifact!.Id, secondArtifact!.Id);
        Assert.Equal(firstArtifact.Sha256, secondArtifact.Sha256);
    }

    [Fact]
    public async Task Xml_requires_successful_check()
    {
        var (session, documentId) = await CreateDocumentAsync();

        // Документ не проверяли: собирать нечего.
        using var notChecked = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        Assert.Equal(HttpStatusCode.Conflict, notChecked.StatusCode);
        Assert.Contains("DOCUMENT_NOT_VERIFIED", await notChecked.Content.ReadAsStringAsync());

        // Проверка с ошибками тоже не даёт XML.
        using var failed = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);
        failed.EnsureSuccessStatusCode();

        using var afterFailedCheck = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        // Скачивание закрыто: проверка не подтвердила содержимое.
        using var download = await session.GetAsync($"/api/v1/documents/{documentId}/xml/download");

        // Просмотр доступен всегда: он не создаёт артефакт и не обещает валидность.
        using var view = await session.GetAsync($"/api/v1/documents/{documentId}/xml");

        Assert.Equal(HttpStatusCode.Conflict, afterFailedCheck.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, download.StatusCode);
        Assert.Equal(HttpStatusCode.OK, view.StatusCode);
    }

    [Fact]
    public async Task Saved_artifact_has_location_and_versions()
    {
        var (session, documentId) = await CreateDocumentAsync();

        await FillAndValidateAsync(session, documentId);

        using var saved = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);

        var artifact = await saved.Content.ReadFromJsonAsync<DocumentXmlArtifactHttpResponse>(Json);

        // Адрес выгрузки приходит и в заголовке, и в теле: по нему скачивается именно этот файл.
        Assert.Equal($"/documents/{documentId}/xml/{artifact!.Sha256}", artifact.Location);
        Assert.Equal(artifact.Location, saved.Headers.Location!.OriginalString);
        Assert.Equal("01.07", artifact.SchemaCode);
        Assert.True(artifact.SerializerVersion > 0);
        Assert.True(artifact.DataVersion > 0);

        // Имя файла: вид, версия схемы, документ и первые восемь символов хеша.
        Assert.Equal($"ПЗ-01.07-{documentId}-{artifact.Sha256[..8]}.xml", artifact.FileName);

        // Повторное сохранение того же файла не создаёт новую выгрузку.
        using var again = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var second = await again.Content.ReadFromJsonAsync<DocumentXmlArtifactHttpResponse>(Json);

        Assert.Equal(artifact.Id, second!.Id);
    }

    [Fact]
    public async Task Artifact_is_downloaded_by_hash_with_version_headers()
    {
        var (session, documentId) = await CreateDocumentAsync();

        await FillAndValidateAsync(session, documentId);

        using var saved = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);
        var artifact = await saved.Content.ReadFromJsonAsync<DocumentXmlArtifactHttpResponse>(Json);

        using var file = await session.GetAsync($"/api/v1/documents/{documentId}/xml/{artifact!.Sha256}");

        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal($"\"{artifact.Sha256}\"", file.Headers.ETag!.Tag);

        Assert.Equal("01.07", Assert.Single(file.Headers.GetValues("X-Schema-Version")));
        Assert.Equal(
            artifact.SerializerVersion.ToString(),
            Assert.Single(file.Headers.GetValues("X-Serializer-Version")));

        var content = await file.Content.ReadAsStringAsync();

        // Формат выгрузки фиксирован: декларация, перевод строки \n, никакого BOM.
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", content.TrimStart('\uFEFF'));
        Assert.DoesNotContain("\r\n", content);

        // Чужой хеш — 404: артефакт по нему не собирался.
        using var unknown = await session.GetAsync(
            $"/api/v1/documents/{documentId}/xml/{new string('0', 64)}");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Xml_rendering_is_deterministic()
    {
        var (session, documentId) = await CreateDocumentAsync();

        await FillAndValidateAsync(session, documentId);

        using var first = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);
        var artifact = await first.Content.ReadFromJsonAsync<DocumentXmlArtifactHttpResponse>(Json);

        using var view = await session.GetAsync($"/api/v1/documents/{documentId}/xml");
        var content = await view.Content.ReadAsStringAsync();

        // Тот же data и та же версия сериализатора дают тот же sha256.
        var hash = Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content)));

        Assert.Equal(artifact!.Sha256, hash);
        Assert.Equal("text/xml", view.Content.Headers.ContentType?.MediaType);
        Assert.Null(view.Content.Headers.ContentDisposition);
    }

    [Fact]
    public async Task Xml_of_edited_document_requires_new_check()
    {
        var (session, documentId) = await CreateDocumentAsync();

        await FillAndValidateAsync(session, documentId);

        using var saved = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);
        saved.EnsureSuccessStatusCode();

        // После правки документа прежний артефакт остаётся, но новый по нему не собирается.
        using var edit = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"999"}""")));
        edit.EnsureSuccessStatusCode();

        using var response = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Viewer_can_read_xml_but_not_save_it()
    {
        var (admin, documentId) = await CreateDocumentAsync();

        await FillAndValidateAsync(admin, documentId);

        using var saved = await admin.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);
        saved.EnsureSuccessStatusCode();

        var invite = await admin.IssueInviteCodeAsync(OrganizationRole.Viewer);
        var viewer = await Session.StartAsync(Client);
        var email = $"viewer-xml-{Guid.NewGuid():N}@example.ru";
        await viewer.AcceptInviteAsync(invite.Code, email);
        await viewer.LoginAsync(email);

        using var file = await viewer.GetAsync($"/api/v1/documents/{documentId}/xml/download");
        using var save = await viewer.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);

        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, save.StatusCode);
    }

    [Fact]
    public async Task Preview_returns_header_participants_and_catalog_labels()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200,5"}""")));
        filled.EnsureSuccessStatusCode();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}/preview");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var preview = await response.Content.ReadFromJsonAsync<DocumentPreviewHttpResponse>(Json);

        Assert.Equal("Записка", preview!.Header.Title);
        Assert.Equal("01.07", preview.Header.SchemaCode);
        Assert.Equal("draft", preview.Header.Status);
        Assert.Equal("Многоквартирный жилой дом", preview.Header.ObjectName);

        // Десять разделов домена: пустые тоже приходят, чтобы форма показала весь документ.
        Assert.Equal(10, preview.Sections.Count);

        var tep = preview.Sections.Single(section => section.Code == "tep");

        Assert.True(tep.Filled);
        Assert.Equal(
            ["Площадь", "Строительный объём"],
            tep.Fields.Select(field => field.Label));
        Assert.Equal("1200,5", tep.Fields[0].Value);
        Assert.Equal(string.Empty, tep.Fields[1].Value);
        Assert.Equal("/Документ/ТЭП/Площадь", tep.Fields[0].XmlPath);

        var participants = preview.Sections.Single(section => section.Code == "participants");

        Assert.False(participants.Filled);
    }

    [Fact]
    public async Task Preview_is_available_for_unchecked_document()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}/preview");

        var preview = await response.Content.ReadFromJsonAsync<DocumentPreviewHttpResponse>(Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.All(preview!.Sections, section => Assert.False(section.Filled));
        Assert.Empty(preview.Participants);
    }

    [Fact]
    public async Task Foreign_document_preview_is_hidden_behind_404()
    {
        var (owner, documentId) = await CreateDocumentAsync();
        Assert.NotNull(owner);

        var stranger = await Session.StartAsync(Client);
        var email = $"stranger-preview-{Guid.NewGuid():N}@example.ru";
        await stranger.RegisterAsync(email, "ООО Чужое");
        await stranger.LoginAsync(email);

        using var response = await stranger.GetAsync($"/api/v1/documents/{documentId}/preview");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Preview_html_uses_server_template_without_xsl()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200,5"}""")));
        filled.EnsureSuccessStatusCode();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}/preview.html");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:",
            response.Headers.GetValues("Content-Security-Policy"));

        var html = await response.Content.ReadAsStringAsync();

        Assert.Contains("<h1>Записка</h1>", html);
        Assert.Contains("Технико-экономические показатели", html);
        Assert.Contains("1200,5", html);
        Assert.Contains("Строительный объём", html);
        Assert.Contains("не заполнено", html);
    }

    [Fact]
    public async Task Preview_html_escapes_values()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"volume":"<script>alert(1)</script>"}""")));
        filled.EnsureSuccessStatusCode();

        using var response = await session.GetAsync($"/api/v1/documents/{documentId}/preview.html");

        var html = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("<script>alert", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public async Task Foreign_document_preview_html_is_hidden_behind_404()
    {
        var (owner, documentId) = await CreateDocumentAsync();
        Assert.NotNull(owner);

        var stranger = await Session.StartAsync(Client);
        var email = $"stranger-html-{Guid.NewGuid():N}@example.ru";
        await stranger.RegisterAsync(email, "ООО Чужое");
        await stranger.LoginAsync(email);

        using var response = await stranger.GetAsync($"/api/v1/documents/{documentId}/preview.html");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_document_requires_antiforgery_token()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var card = await session.GetAsync($"/api/v1/documents/{documentId}");
        var projectId = (await card.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json))!.Document.ProjectId;

        // Без токена создание не проходит: атрибут добавлен вместе с этим срезом.
        session.ClearCsrfToken();

        using var response = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = "Без токена", schemaCode = "01.07" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ANTIFORGERY_TOKEN_INVALID", await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Вошедшая сессия и созданный ею документ в новом проекте.
    /// </summary>
    /// <remarks>
    /// Версия схемы заводится в базе стенда заранее: сценария загрузки комплекта
    /// схем ещё нет (§12 контракта), а создание документа требует действующую версию.
    /// </remarks>
    private async Task<(Session Session, long DocumentId)> CreateDocumentAsync()
    {
        await EnsureSchemaAsync();

        var session = await Session.StartAsync(Client);
        var email = $"editor-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО Редактор");
        await session.LoginAsync(email);

        using var project = await session.PostAsync(
            "/api/v1/projects",
            new CreateProjectHttpRequest(
                $"Проект {Guid.NewGuid():N}"[..20],
                "Многоквартирный жилой дом",
                "Construction",
                "NonIndustrial",
                AddressText: "г. Екатеринбург, ул. Ленина, 15"));

        var projectRaw = await project.Content.ReadAsStringAsync();
        Assert.True(project.IsSuccessStatusCode, $"Проект не создан ({(int)project.StatusCode}): {projectRaw}");
        var projectId = JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(projectRaw, Json)!.Project.Id;

        using var document = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = "Записка", schemaCode = "01.07" });

        var documentRaw = await document.Content.ReadAsStringAsync();
        Assert.True(document.IsSuccessStatusCode, $"Документ не создан ({(int)document.StatusCode}): {documentRaw}");

        // Ответ на создание — строка списка документов; карточка читается отдельно.
        var created = JsonSerializer.Deserialize<DocumentHttpResponse>(documentRaw, Json);

        return (session, created!.Id);
    }

    [Fact]
    public async Task Object_snapshot_is_edited_in_document()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}/object",
            JsonContent.Create(new UpdateDocumentObjectHttpRequest(
                ObjectName: "Жилой дом, корпус 2",
                OktmoCode: "65701000")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var card = await response.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);

        Assert.Equal("Жилой дом, корпус 2", card!.Object.ObjectName);
        Assert.Equal("65701000", card.Object.OktmoCode);
        Assert.Equal("Construction", card.Object.WorkType);
    }

    [Fact]
    public async Task Invalid_object_code_is_rejected()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}/object",
            JsonContent.Create(new UpdateDocumentObjectHttpRequest(WorkType: "Строительство")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Participants_are_added_edited_and_removed()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var added = await session.PostAsync(
            $"/api/v1/documents/{documentId}/participants",
            new AddParticipantHttpRequest(
                "Gip", "Individual", "Иванов Иван Иванович",
                Position: "Главный инженер проекта", Snils: "12345678901", NrsNopriz: "П-123456"));

        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        var participants = await added.Content.ReadFromJsonAsync<DocumentParticipantHttpResponse[]>(Json);
        var participant = Assert.Single(participants!);

        Assert.Equal("Gip", participant.Kind);
        Assert.Equal("Главный инженер проекта", participant.Position);

        using var edited = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}/participants/Gip",
            JsonContent.Create(new UpdateParticipantHttpRequest(Position: "ГИП", Order: 2)));

        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);

        var afterEdit = await edited.Content.ReadFromJsonAsync<DocumentParticipantHttpResponse[]>(Json);
        var editedParticipant = Assert.Single(afterEdit!);

        Assert.Equal("ГИП", editedParticipant.Position);
        Assert.Equal(2, editedParticipant.Order);

        using var removed = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/documents/{documentId}/participants/Gip",
            content: null);

        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Empty((await removed.Content.ReadFromJsonAsync<DocumentParticipantHttpResponse[]>(Json))!);
    }

    [Fact]
    public async Task Second_gip_is_conflict()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var first = await session.PostAsync(
            $"/api/v1/documents/{documentId}/participants",
            new AddParticipantHttpRequest("Gip", "Individual", "Иванов Иван Иванович"));
        first.EnsureSuccessStatusCode();

        using var second = await session.PostAsync(
            $"/api/v1/documents/{documentId}/participants",
            new AddParticipantHttpRequest("Gip", "Individual", "Петров Пётр Петрович"));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("PARTICIPANT_DUPLICATE_GIP", await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Participant_with_invalid_snils_is_rejected()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.PostAsync(
            $"/api/v1/documents/{documentId}/participants",
            new AddParticipantHttpRequest("Designer", "Organization", "ООО Проект", Snils: "12-34"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_participant_returns_404()
    {
        var (session, documentId) = await CreateDocumentAsync();

        using var response = await session.SendAsync(
            HttpMethod.Delete,
            $"/api/v1/documents/{documentId}/participants/Gip",
            content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Версия схемы 01.07 с каталогом полей: без неё документ не создать.</summary>
    /// <summary>Заполняет ТЭП и проводит успешную проверку: только после неё собирается XML.</summary>
    private static async Task FillAndValidateAsync(Session session, long documentId)
    {
        using var filled = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/tep",
            JsonContent.Create(new FillSectionHttpRequest("""{"area":"1200,5"}""")));
        filled.EnsureSuccessStatusCode();

        using var check = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);

        var raw = await check.Content.ReadAsStringAsync();
        Assert.True(check.StatusCode == HttpStatusCode.OK, $"Проверка не прошла ({(int)check.StatusCode}): {raw}");

        var result = JsonSerializer.Deserialize<DocumentCheckHttpResponse>(raw, Json)!;

        Assert.True(result.Ok, string.Join("; ", result.Errors.Select(issue => $"{issue.Code}: {issue.Message}")));
    }

    [Fact]
    public async Task Audit_regressions_zero_id_archived_version_responsible_and_partial_contours()
    {
        var (session, documentId) = await CreateDocumentAsync();

        // 1. id <= 0 возвращает 404, а не 500
        using var zeroDoc = await session.GetAsync("/api/v1/documents/0");
        Assert.Equal(HttpStatusCode.NotFound, zeroDoc.StatusCode);

        // 2. Частичная проверка contours=["rules"] НЕ выставляет verified / canDownloadXml=true
        using var partialCheck = await session.PostAsync(
            $"/api/v1/documents/{documentId}/validate",
            new ValidateDocumentHttpRequest(["rules"]));
        Assert.Equal(HttpStatusCode.OK, partialCheck.StatusCode);
        using var afterPartial = await session.GetAsync($"/api/v1/documents/{documentId}");
        var partialCard = await afterPartial.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);
        Assert.NotEqual("verified", partialCard!.Document.Status);
        Assert.False(partialCard.CanDownloadXml);

        // 3. PATCH responsibleUserId с участником проекта возвращает 200 и заполняет Responsible
        using var meResp = await session.GetAsync("/api/v1/me");
        var me = await meResp.Content.ReadFromJsonAsync<JsonElement>(Json);
        var myId = me.GetProperty("id").GetInt64();
        using var assignResp = await session.SendAsync(
            HttpMethod.Patch,
            $"/api/v1/documents/{documentId}",
            JsonContent.Create(new UpdateDocumentHttpRequest(ResponsibleUserId: myId)));
        Assert.Equal(HttpStatusCode.OK, assignResp.StatusCode);
        var assignedCard = await assignResp.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);
        Assert.NotNull(assignedCard!.Responsible);
        Assert.Equal(myId, assignedCard.Responsible!.Id);

        // 4. В архивном документе создание версии заблокировано (409)
        using var archived = await session.PostAsync($"/api/v1/documents/{documentId}/archive", body: null);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        using var blockedVer = await session.PostAsync(
            $"/api/v1/documents/{documentId}/versions",
            new CreateVersionHttpRequest("На архивном"));
        Assert.Equal(HttpStatusCode.Conflict, blockedVer.StatusCode);
    }

    private async Task EnsureSchemaAsync()
    {
        await using var context = _fixture.NewContext();

        if (await context.SchemaVersions.AnyAsync(item => item.Code == "01.07"))
            return;

        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.07", "Редакция 01.07", now, now, "test");

        // Два поля ТЭП: по ним проверяется прогресс, заполнение раздела и выгрузка XML.
        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "01.07.xsd", "01.07.xsd", 100, new string('b', 64), null)],
            [
                SchemaField.Define(
                    "tep.area", "tep", "Площадь", FieldKind.Number,
                    required: true, sortOrder: 1, xmlPath: "/Документ/ТЭП/Площадь"),
                SchemaField.Define(
                    "tep.volume", "tep", "Строительный объём", FieldKind.Number,
                    required: false, sortOrder: 2, xmlPath: "/Документ/ТЭП/Объём"),
            ],
            now,
            "test");

        context.SchemaVersions.Add(schema);
        await context.SaveChangesAsync();

        // Файл комплекта хранится байтами: по нему проверяется собранный XML.
        context.SchemaPackageFiles.Add(
            new SchemaPackageFile(
                schema,
                SchemaFileKind.Xsd,
                "01.07.xsd",
                "application/xml",
                System.Text.Encoding.UTF8.GetBytes(Xsd),
                now,
                "test"));

        await context.SaveChangesAsync();
    }

    /// <summary>Схема выгрузки: ТЭП с площадью и объёмом.</summary>
    private const string Xsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.07"
                   xmlns="urn:memorandum:note:01.07"
                   elementFormDefault="qualified">
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="ТЭП" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="Площадь" type="xs:decimal" minOccurs="0" />
                      <xs:element name="Объём" type="xs:decimal" minOccurs="0" />
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;
}