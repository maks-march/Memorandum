using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Memorandum.Application.Documents.Models;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;
using Memorandum.Tests.Infrastructure.Api;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Memorandum.Tests.Api;

/// <summary>Вложения документа: загрузка, список, скачивание, удаление и пределы.</summary>
public sealed class DocumentAttachmentsApiTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Uploaded_file_is_listed_and_downloaded_with_original_name()
    {
        var (factory, session, documentId) = await SetupAsync();

        await using (factory)
        {
            using var uploaded = await UploadAsync(session, documentId, "Акт обследования.pdf", "application/pdf", Pdf());

            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);

            var created = await uploaded.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse>(Json);

            Assert.NotNull(created);
            Assert.Equal("Акт обследования.pdf", created.FileName);
            Assert.Equal("basis", created.Section);
            Assert.Equal("basis.documents.file", created.FieldId);
            Assert.Equal(0, created.RowIndex);
            Assert.Equal(64, created.Sha256.Length);
            Assert.Equal(Pdf().Length, created.SizeBytes);

            using var list = await session.GetAsync($"/api/v1/documents/{documentId}/attachments?section=basis");

            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.NotNull(list.Headers.ETag);

            var items = await list.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse[]>(Json);

            Assert.NotNull(items);
            Assert.Equal(created.Id, Assert.Single(items).Id);

            using var file = await session.GetAsync($"/api/v1/documents/{documentId}/attachments/{created.Id}");

            Assert.Equal(HttpStatusCode.OK, file.StatusCode);
            Assert.Equal("application/pdf", file.Content.Headers.ContentType?.MediaType);
            Assert.Contains("Акт обследования.pdf", file.Content.Headers.ContentDisposition?.FileNameStar);

            // Хеш и в ETag, и в описании: файл под тем же именем не подменится в кеше.
            Assert.Equal($"\"{created.Sha256}\"", file.Headers.ETag?.ToString());

            // Аудит: загрузка записана вместе с именем файла и хешем.
            await using var context = factory.NewContext();
            var entry = await context.AuditEntries
                .SingleAsync(item => item.Entity == "attachment" && item.Action == "AttachmentUploaded");

            Assert.Contains("Акт обследования.pdf", entry.PayloadJson);
            Assert.Contains(created.Sha256, entry.PayloadJson);
        }
    }

    [Fact]
    public async Task Attachment_accepts_a_dynamic_section_declared_by_the_schema_manifest()
    {
        var (factory, session, documentId) = await SetupAsync("customsection", "98.01");
        await using (factory)
        {
            using var uploaded = await UploadAsync(session, documentId, "note.pdf", "application/pdf", Pdf(), "customsection");
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
            var dto = await uploaded.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse>(Json);
            Assert.Equal("customsection", dto!.Section);

            using var list = await session.GetAsync($"/api/v1/documents/{documentId}/attachments?section=customsection");
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Single(await list.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse[]>(Json) ?? []);
        }
    }

    [Fact]
    public async Task Repeated_upload_returns_same_attachment_and_keeps_one_record()
    {
        var (factory, session, documentId) = await SetupAsync();

        await using (factory)
        {
            using var first = await UploadAsync(session, documentId, "Акт.pdf", "application/pdf", Pdf());
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);

            var created = await first.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse>(Json);

            // Тот же файл под другим именем: дедупликация по содержимому, не по имени.
            using var second = await UploadAsync(session, documentId, "Акт-копия.pdf", "application/pdf", Pdf());

            Assert.Equal(HttpStatusCode.OK, second.StatusCode);

            var repeated = await second.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse>(Json);

            Assert.Equal(created!.Id, repeated!.Id);
            Assert.Equal("Акт.pdf", repeated.FileName);

            await using var context = factory.NewContext();
            Assert.Equal(1, await context.Attachments.CountAsync(item => item.DocumentId == documentId));
        }
    }

    [Fact]
    public async Task Foreign_document_attachment_is_not_found()
    {
        var (factory, owner, documentId) = await SetupAsync();

        await using (factory)
        {
            using var uploaded = await UploadAsync(owner, documentId, "Акт.pdf", "application/pdf", Pdf());
            var created = await uploaded.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse>(Json);

            // Другая организация: документ неотличим от несуществующего.
            var stranger = await Session.StartAsync(factory.CreateClient());
            var strangerEmail = $"stranger-{Guid.NewGuid():N}@example.ru";
            await stranger.RegisterAsync(strangerEmail, "ООО «Чужое»");
            await stranger.LoginAsync(strangerEmail);

            using var list = await stranger.GetAsync($"/api/v1/documents/{documentId}/attachments");
            Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);

            using var file = await stranger.GetAsync($"/api/v1/documents/{documentId}/attachments/{created!.Id}");
            Assert.Equal(HttpStatusCode.NotFound, file.StatusCode);
        }
    }

    [Fact]
    public async Task Forbidden_type_and_oversized_file_are_rejected()
    {
        var (factory, session, documentId) = await SetupAsync();

        await using (factory)
        {
            // Исполняемое расширение запрещено даже под видом известного типа.
            using var executable = await UploadAsync(session, documentId, "setup.exe", "application/octet-stream", [1, 2, 3]);
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, executable.StatusCode);
            Assert.Contains("FILE_TYPE_NOT_ALLOWED", await executable.Content.ReadAsStringAsync());

            // Расширение из списка, но тип содержимого не тот: под видом pdf — что угодно нельзя.
            using var disguised = await UploadAsync(session, documentId, "акт.pdf", "text/html", Pdf());
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, disguised.StatusCode);

            var big = new byte[DocumentAttachment.MaxSizeBytes + 1];

            using var oversized = await UploadAsync(session, documentId, "акт.pdf", "application/pdf", big);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
            Assert.Contains("FILE_TOO_LARGE", await oversized.Content.ReadAsStringAsync());

            await using var context = factory.NewContext();
            Assert.Equal(0, await context.Attachments.CountAsync(item => item.DocumentId == documentId));
        }
    }

    [Fact]
    public async Task Attachment_limit_stops_the_eleventh_file()
    {
        var (factory, session, documentId) = await SetupAsync();

        await using (factory)
        {
            for (var index = 0; index < DocumentAttachment.MaxPerDocument; index++)
            {
                using var uploaded = await UploadAsync(
                    session, documentId, $"акт-{index}.pdf", "application/pdf", Pdf(index));

                Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
            }

            using var extra = await UploadAsync(session, documentId, "лишний.pdf", "application/pdf", Pdf(99));

            Assert.Equal(HttpStatusCode.Conflict, extra.StatusCode);
            Assert.Contains("ATTACHMENT_LIMIT", await extra.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Deleting_attachment_removes_record_and_file()
    {
        var (factory, session, documentId) = await SetupAsync();

        await using (factory)
        {
            using var uploaded = await UploadAsync(session, documentId, "Акт.pdf", "application/pdf", Pdf());
            var created = await uploaded.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse>(Json);

            using var deleted = await session.SendAsync(
                HttpMethod.Delete,
                $"/api/v1/documents/{documentId}/attachments/{created!.Id}",
                content: null);

            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

            using var list = await session.GetAsync($"/api/v1/documents/{documentId}/attachments");
            var items = await list.Content.ReadFromJsonAsync<DocumentAttachmentHttpResponse[]>(Json);

            Assert.Empty(items!);

            // Повторное удаление: вложения уже нет.
            using var again = await session.SendAsync(
                HttpMethod.Delete,
                $"/api/v1/documents/{documentId}/attachments/{created.Id}",
                content: null);

            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

            await using var context = factory.NewContext();
            Assert.Equal(1, await context.AuditEntries.CountAsync(item => item.Action == "AttachmentDeleted"));
        }
    }

    /// <summary>Пользователь с организацией и документом в ней.</summary>
    private static async Task<(MemorandumApiFactory Factory, Session Session, long DocumentId)> SetupAsync(
        string sectionCode = "basis", string schemaCode = "01.07")
    {
        var storage = Path.Combine(Path.GetTempPath(), $"attachments-{Guid.NewGuid():N}");
        var factory = new MemorandumApiFactory
        {
            Settings =
            {
                ["Attachments:RootPath"] = storage,
            },
        };

        // Клиент запускает приложение: до этого строка подключения стенда ещё не собрана.
        var session = await Session.StartAsync(factory.CreateClient());
        // [fix(backend-ci)] Исправлен порядок аргументов EnsureSchemaAsync(factory, sectionCode, schemaCode).
        await EnsureSchemaAsync(factory, sectionCode, schemaCode);
        var email = $"attachments-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО «Вложения»");
        await session.LoginAsync(email);

        using var project = await session.PostAsync(
            "/api/v1/projects",
            new CreateProjectHttpRequest(
                $"Комплекс {Guid.NewGuid():N}"[..20],
                "Многоквартирный жилой дом",
                "Construction",
                "NonIndustrial",
                AddressText: "г. Екатеринбург, ул. Ленина, 15"));

        var projectRaw = await project.Content.ReadAsStringAsync();
        Assert.True(project.StatusCode == HttpStatusCode.Created, $"Проект не создан: {projectRaw}");
        var projectId = JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(projectRaw, Json)!.Project.Id;

        using var document = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = "Записка", schemaCode });

        var documentRaw = await document.Content.ReadAsStringAsync();
        Assert.True(document.StatusCode == HttpStatusCode.Created, $"Документ не создан: {documentRaw}");
        var documentId = JsonSerializer.Deserialize<DocumentHttpResponse>(documentRaw, Json)!.Id;

        return (factory, session, documentId);
    }

    /// <summary>Действующая версия схемы: без неё документ не создать.</summary>
    /// <remarks>
    /// Комплект схем загружается админкой, а не сценарием документа, поэтому версия
    /// заводится в базе стенда. Вложениям XSD не нужен: файл не влияет на выгрузку.
    /// </remarks>
    private static async Task EnsureSchemaAsync(
        MemorandumApiFactory factory, string sectionCode = "basis", string schemaCode = "01.07")
    {
        await using var context = factory.NewContext();

        if (await context.SchemaVersions.AnyAsync(item => item.Code == schemaCode))
            return;

        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, schemaCode, $"Редакция {schemaCode}", now, now, "test");

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "01.07.xsd", "01.07.xsd", 100, new string('b', 64), null)],
            [
                SchemaField.Define(
                    $"{sectionCode}.documents.file", sectionCode, "Документ-основание", FieldKind.String,
                    required: true, sortOrder: 1, xmlPath: "/Документ/Основание/Документ"),
            ],
            now,
            "test");

        schema.MarkCompiled(
            "01.07.xsd", null, schema.Fields.ToArray(), now, "test",
            sections: [SchemaSection.Define(sectionCode, "Раздел теста", 1)]);
        context.SchemaVersions.Add(schema);
        await context.SaveChangesAsync();
    }

    /// <summary>Форма загрузки: файл и место в документе.</summary>
    private static Task<HttpResponseMessage> UploadAsync(
        Session session,
        long documentId,
        string fileName,
        string contentType,
        byte[] content,
        string section = "basis")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(section), "section" },
            { new StringContent($"{section}.documents.file"), "fieldId" },
            { new StringContent("0"), "rowIndex" },
        };

        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);

        return session.PostAsync($"/api/v1/documents/{documentId}/attachments", (HttpContent)form);
    }

    /// <summary>Файл с сигнатурой PDF: содержимое не важно, важны тип и хеш.</summary>
    private static byte[] Pdf(int marker = 0) =>
        [.. "%PDF-1.7\n"u8.ToArray(), .. Encoding.UTF8.GetBytes($"акт {marker}")];
}
