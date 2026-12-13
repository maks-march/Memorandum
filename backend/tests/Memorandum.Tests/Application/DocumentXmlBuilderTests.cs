using System.Xml.Linq;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Schemas;

namespace Memorandum.Tests.Application;

/// <summary>Сборка XML по каталогу полей и проверка его по XSD комплекта схемы.</summary>
public sealed class DocumentXmlBuilderTests
{
    private const string Xsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.30"
                   xmlns="urn:memorandum:note:01.30"
                   elementFormDefault="qualified">
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Объект" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="Наименование" type="xs:string" minOccurs="0" />
                      <xs:element name="ОКТМО" type="xs:string" minOccurs="0" />
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
                <xs:element name="ТЭП" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="Площадь" type="xs:decimal" minOccurs="0" />
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    [Fact]
    public void Xml_repeats_catalog_paths_and_uses_schema_namespace()
    {
        var schema = Schema();

        var xml = DocumentXmlBuilder.BuildString(
            """{"object":{"name":"Жилой дом"},"tep":{"area":"1200.5"}}""",
            schema);

        var root = XDocument.Parse(xml).Root!;

        Assert.Equal("Документ", root.Name.LocalName);
        Assert.Equal("urn:memorandum:note:01.30", root.Name.NamespaceName);
        Assert.Equal("Жилой дом", root.Element(Ns("Объект"))!.Element(Ns("Наименование"))!.Value);
        Assert.Equal("1200.5", root.Element(Ns("ТЭП"))!.Element(Ns("Площадь"))!.Value);
    }

    [Fact]
    public void Empty_fields_are_not_written()
    {
        var xml = DocumentXmlBuilder.BuildString("""{"tep":{"area":""}}""", Schema());

        Assert.DoesNotContain("Площадь", xml);
    }

    [Fact]
    public void Validation_passes_for_filled_document()
    {
        var result = DocumentXmlValidator.Validate("""{"tep":{"area":"1200.5"}}""", Schema());

        Assert.True(result.IsBuilt, result.Error);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Validation_reports_mismatch_with_schema()
    {
        // Каталог разрешает строку в числовом поле схемы — XSD ловит это как ошибку.
        var result = DocumentXmlValidator.Validate("""{"tep":{"area":"много"}}""", Schema());

        Assert.True(result.IsBuilt, result.Error);
        Assert.Contains(result.Issues, issue => issue.Code == "VALIDATION_FAILED" && issue.IsError);
    }

    [Fact]
    public void Missing_package_is_reported_without_xml()
    {
        var schema = Schema(withPackage: false);

        var result = DocumentXmlValidator.Validate("{}", schema);

        Assert.False(result.IsBuilt);
        Assert.Contains("не загружен", result.Error);
    }

    [Fact]
    public void Document_without_schema_is_reported()
    {
        var result = DocumentXmlValidator.Validate("{}", schema: null);

        Assert.False(result.IsBuilt);
        Assert.Contains("схемы", result.Error);
    }

    private static XName Ns(string name) => XName.Get(name, "urn:memorandum:note:01.30");

    private static SchemaVersion Schema(bool withPackage = true)
    {
        var schema = SchemaVersion
            .Register("01.30", "Редакция 01.30", TestHelpers.Now, TestHelpers.Now)
            .WithId(30);

        // Порядок как при публикации комплекта: файлы, каталог, компиляция.
        if (withPackage)
        {
            schema.ReplacePackage(
                [
                    new SchemaPackageFile(
                        SchemaFileKind.Xsd,
                        "main.xsd",
                        "application/xml",
                        System.Text.Encoding.UTF8.GetBytes(Xsd),
                        TestHelpers.Now),
                ],
                TestHelpers.Now);
        }

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "main.xsd", "main.xsd", 100, new string('b', 64), null)],
            [
                SchemaField.Define("object.name", "object", "Наименование", FieldKind.String, false, 1, xmlPath: "/Документ/Объект/Наименование"),
                SchemaField.Define("object.oktmo", "object", "ОКТМО", FieldKind.String, false, 2, xmlPath: "/Документ/Объект/ОКТМО"),
                SchemaField.Define("tep.area", "tep", "Площадь", FieldKind.Number, false, 3, xmlPath: "/Документ/ТЭП/Площадь"),
            ],
            TestHelpers.Now);

        schema.MarkCompiled("main.xsd", "urn:memorandum:note:01.30", schema.Fields.ToArray(), TestHelpers.Now);

        return schema;
    }
}
