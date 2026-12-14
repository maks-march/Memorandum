using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts.Projects;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;
using Memorandum.Tests.Infrastructure;
using Memorandum.Tests.Infrastructure.Api;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Memorandum.Tests.Api;

/// <summary>
/// Вложения в контуре правил: поле-файл обязано иметь приложенный документ,
/// правка файлов не закрывает скачивание выгрузки.
/// </summary>
public sealed class AttachmentRuleApiTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const string FileField = "basis.documents.file";

    [Fact]
    public async Task Validation_requires_attached_file_and_keeps_xml_download_open_after_upload()
    {
        using var factory = new MemorandumApiFactory
        {
            Settings =
            {
                ["Attachments:RootPath"] = Path.Combine(Path.GetTempPath(), $"attachments-rule-{Guid.NewGuid():N}"),
            },
        };

        // Клиент запускает приложение: до этого строка подключения стенда ещё не собрана.
        var session = await Session.StartAsync(factory.CreateClient());
        await EnsureSchemaAsync(factory);

        var email = $"attachments-rule-{Guid.NewGuid():N}@example.ru";
        await session.RegisterAsync(email, "ООО «Правила»");
        await session.LoginAsync(email);

        var documentId = await CreateDocumentAsync(session);

        // Основание указано — значит к нему нужен документ: так выглядит реальное правило.
        using var section = await session.SendAsync(
            HttpMethod.Put,
            $"/api/v1/documents/{documentId}/sections/basis",
            JsonContent.Create(new FillSectionHttpRequest("""{"hasBasis":"Да"}""")));

        Assert.Equal(HttpStatusCode.OK, section.StatusCode);

        // Файла нет: обязательность условия выполнена, значит замечание про сам файл.
        var first = await ValidateAsync(session, documentId);

        Assert.False(first.Ok);
        Assert.Contains(
            first.Errors,
            issue => issue.Code == DocumentIssueCodes.AttachedFileMissing
                     && issue.FieldId == FileField
                     && issue.Contour == "rules");

        // Проверки для выгрузки мало: прикладываем файл — и документ проходит.
        using var uploaded = await UploadAsync(session, documentId);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);

        var second = await ValidateAsync(session, documentId);
        Assert.True(second.Ok, string.Join("; ", second.Errors.Select(issue => issue.Message)));

        using var saved = await session.PostAsync($"/api/v1/documents/{documentId}/xml", body: null);
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);

        // Файл не входит в XML: второй файл не снимает отметку проверки и не закрывает скачивание.
        using var another = await UploadAsync(session, documentId, fileName: "Письмо.pdf");
        Assert.Equal(HttpStatusCode.Created, another.StatusCode);

        using var download = await session.GetAsync($"/api/v1/documents/{documentId}/xml/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);

        using var card = await session.GetAsync($"/api/v1/documents/{documentId}");
        var details = await card.Content.ReadFromJsonAsync<DocumentDetailsHttpResponse>(Json);

        Assert.Equal("verified", details!.Document.Status);
        Assert.True(details.CanDownloadXml);
    }

    private static async Task<DocumentCheckHttpResponse> ValidateAsync(Session session, long documentId)
    {
        using var check = await session.PostAsync($"/api/v1/documents/{documentId}/validate", body: null);

        var raw = await check.Content.ReadAsStringAsync();
        Assert.True(check.StatusCode == HttpStatusCode.OK, $"Проверка не прошла ({(int)check.StatusCode}): {raw}");

        return JsonSerializer.Deserialize<DocumentCheckHttpResponse>(raw, Json)!;
    }

    private static async Task<long> CreateDocumentAsync(Session session)
    {
        using var project = await session.PostAsync(
            "/api/v1/projects",
            new CreateProjectHttpRequest(
                $"Правила {Guid.NewGuid():N}"[..20],
                "Многоквартирный жилой дом",
                "Construction",
                "NonIndustrial",
                AddressText: "г. Екатеринбург, ул. Ленина, 15"));

        var projectRaw = await project.Content.ReadAsStringAsync();
        Assert.True(project.StatusCode == HttpStatusCode.Created, $"Проект не создан: {projectRaw}");
        var projectId = JsonSerializer.Deserialize<ProjectDetailsHttpResponse>(projectRaw, Json)!.Project.Id;

        using var document = await session.PostAsync(
            $"/api/v1/projects/{projectId}/documents",
            new { title = "Записка", schemaCode = "01.07" });

        var documentRaw = await document.Content.ReadAsStringAsync();
        Assert.True(document.StatusCode == HttpStatusCode.Created, $"Документ не создан: {documentRaw}");

        return JsonSerializer.Deserialize<DocumentHttpResponse>(documentRaw, Json)!.Id;
    }

    private static Task<HttpResponseMessage> UploadAsync(
        Session session,
        long documentId,
        string fileName = "Акт.pdf")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("basis"), "section" },
            { new StringContent(FileField), "fieldId" },
        };

        var content = new ByteArrayContent(Encoding.UTF8.GetBytes($"акт {fileName}"));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        form.Add(content, "file", fileName);

        return session.PostAsync($"/api/v1/documents/{documentId}/attachments", (HttpContent)form);
    }

    /// <summary>Схема с полем-файлом: правило срабатывает всегда, остальное пусто.</summary>
    private static async Task EnsureSchemaAsync(MemorandumApiFactory factory)
    {
        await using var context = factory.NewContext();

        if (await context.SchemaVersions.AnyAsync(item => item.Code == "01.07"))
            return;

        var now = DateTime.UtcNow;
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.07", "Редакция 01.07", now, now, "test");

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "01.07.xsd", "01.07.xsd", 100, new string('b', 64), null)],
            [
                SchemaField.Define(
                    FileField, "basis", "Документ-основание", FieldKind.String,
                    required: false, sortOrder: 1, format: "file", xmlPath: "/Документ/Основание/Документ",
                    rules: """
                        [{"when":"basis.hasBasis == 'Да'", "required":true,
                          "message":"Приложите документ-основание"}]
                        """),
            ],
            now,
            "test");

        context.SchemaVersions.Add(schema);
        await context.SaveChangesAsync();

        // Комплект схемы: без XSD контур xsd не запускается и проверка не подтверждает документ.
        context.SchemaPackageFiles.Add(
            new SchemaPackageFile(
                schema,
                SchemaFileKind.Xsd,
                "01.07.xsd",
                "application/xml",
                Encoding.UTF8.GetBytes(Xsd),
                now,
                "test"));

        await context.SaveChangesAsync();
    }

    /// <summary>Схема выгрузки: корень без детей — у поля-файла в XML узлов нет.</summary>
    private const string Xsd = """""
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:any minOccurs="0" maxOccurs="unbounded" processContents="lax" namespace="##any"/>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """"";
}
