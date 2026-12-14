using System.Text;
using Memorandum.Application.Documents;
using Memorandum.Application.Documents.Xml;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;
using OrganizationEntity = Memorandum.Domain.Organizations.Organization;

namespace Memorandum.Tests.Application;

/// <summary>HTML-предпросмотр: XSL из комплекта и серверный шаблон без него.</summary>
public sealed class DocumentPreviewRendererTests
{
    private const string Xsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.40"
                   xmlns="urn:memorandum:note:01.40"
                   elementFormDefault="qualified">
          <xs:element name="Документ" type="xs:string" />
        </xs:schema>
        """;

    private const string Xsl = """
        <?xml version="1.0" encoding="utf-8"?>
        <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
          <xsl:output method="html" encoding="utf-8" />
          <xsl:template match="/">
            <html><body><p class="from-xsl">Предпросмотр по XSL</p></body></html>
          </xsl:template>
        </xsl:stylesheet>
        """;

    [Fact]
    public void Xsl_from_package_builds_html_from_check_xml()
    {
        var schema = Schema(withXsl: true);
        var document = DocumentWithCheck(schema, xml: "<Документ xmlns=\"urn:memorandum:note:01.40\">значение</Документ>");

        var html = DocumentPreviewRenderer.Render(Preview(), document, schema);

        Assert.Contains("from-xsl", html);
    }

    [Fact]
    public void Without_xsl_server_template_is_used()
    {
        var schema = Schema(withXsl: false);
        var document = DocumentWithCheck(schema, xml: null);

        var html = DocumentPreviewRenderer.Render(Preview(), document, schema);

        Assert.Contains("<h1>Записка</h1>", html);
        Assert.Contains("Площадь", html);
        Assert.Contains("1200,5", html);
        Assert.Contains("не заполнено", html);
    }

    [Fact]
    public void Broken_xsl_falls_back_to_template()
    {
        var schema = Schema(withXsl: true, xsl: "<xsl:stylesheet");
        var document = DocumentWithCheck(schema, xml: "<Документ />");

        var html = DocumentPreviewRenderer.Render(Preview(), document, schema);

        Assert.Contains("<h1>Записка</h1>", html);
    }

    [Fact]
    public void Values_are_escaped_in_template()
    {
        var schema = Schema(withXsl: false);
        var document = DocumentWithCheck(schema, xml: null);

        var preview = Preview(area: "<b>1200</b>");

        var html = DocumentPreviewRenderer.Render(preview, document, schema);

        Assert.DoesNotContain("<b>1200</b>", html);
        Assert.Contains("&lt;b&gt;1200&lt;/b&gt;", html);
    }

    private static DocumentPreviewDto Preview(string area = "1200,5") =>
        new(
            new DocumentPreviewHeaderDto(
                "Записка",
                "01.40",
                "Редакция 01.40",
                "draft",
                "Проект",
                "ООО «Проект»",
                "Дом",
                null,
                null,
                "Construction",
                "NonIndustrial"),
            [],
            [
                new DocumentPreviewSectionDto(
                    "tep",
                    "Технико-экономические показатели",
                    Filled: true,
                    [
                        new DocumentPreviewFieldDto("tep.area", "Площадь", area, null, "/Документ/ТЭП/Площадь"),
                        new DocumentPreviewFieldDto("tep.volume", "Объём", string.Empty, null, "/Документ/ТЭП/Объём"),
                    ]),
            ]);

    private static OrganizationEntity Organization() =>
        OrganizationEntity.Create("ООО «Проект»", TestHelpers.Now).WithId(1);

    private static Document DocumentWithCheck(SchemaVersion schema, string? xml)
    {
        var project = Project
            .Create(
                Organization(),
                "Проект",
                "Дом",
                WorkType.Construction,
                ObjectKind.NonIndustrial,
                TestHelpers.Now)
            .WithId(2);

        var document = Document
            .Create(project, Organization(), schema, "Записка", TestHelpers.Now)
            .WithId(3);

        if (xml is not null)
        {
            var check = document.RecordCheck(true, [], TestHelpers.Now, xmlText: xml);
            document.RecordXml(check, new string('c', 64), Encoding.UTF8.GetByteCount(xml), TestHelpers.Now, content: xml);
        }

        return document;
    }

    private static SchemaVersion Schema(bool withXsl, string? xsl = null)
    {
        var schema = SchemaVersion
            .Register(DocumentKinds.Default, null, "01.40", "Редакция 01.40", TestHelpers.Now, TestHelpers.Now)
            .WithId(40);

        var files = new List<SchemaPackageFile>
        {
            new(SchemaFileKind.Xsd, "main.xsd", "application/xml", Encoding.UTF8.GetBytes(Xsd), TestHelpers.Now),
        };

        if (withXsl)
        {
            files.Add(new SchemaPackageFile(
                SchemaFileKind.Xsl,
                "note.xsl",
                "application/xslt+xml",
                Encoding.UTF8.GetBytes(xsl ?? Xsl),
                TestHelpers.Now));
        }

        schema.ReplacePackage(files, TestHelpers.Now);

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "main.xsd", "main.xsd", 100, new string('b', 64), null)],
            [SchemaField.Define("tep.area", "tep", "Площадь", FieldKind.Number, false, 1, xmlPath: "/Документ/ТЭП/Площадь")],
            TestHelpers.Now);

        schema.MarkCompiled("main.xsd", "urn:memorandum:note:01.40", schema.Fields.ToArray(), TestHelpers.Now);

        return schema;
    }
}
