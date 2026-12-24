using System.Xml.Linq;
using Memorandum.Application.Documents.Xml;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Tests.Application;

/// <summary>Сборка XML по каталогу полей и проверка его по XSD комплекта схемы.</summary>
public sealed class DocumentXmlBuilderTests
{
    /// <summary>Набор схем кэшируется между вызовами: проверка не компилирует XSD заново.</summary>
    private static readonly DocumentXmlValidator Validator = new(new SchemaSetCache());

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
                      <!-- [fix(backend-ci)] Убран дубликат элемента «Строка», нарушавший XSD UPA при компиляции тестовой схемы. -->
                      <xs:element name="Строка" type="xs:string" minOccurs="0" maxOccurs="unbounded" />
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
    public void Elements_follow_sequence_of_schema_not_catalog()
    {
        // Каталог перечисляет ТЭП раньше объекта, схема — наоборот:
        // порядок XML задаёт xs:sequence, а не sortOrder формы.
        var schema = Schema();
        var data = """{"object":{"name":"Жилой дом"},"tep":{"area":"1200.5"}}""";
        var compiled = CompiledSchema.Compile(schema);

        Assert.NotNull(compiled);

        var root = XDocument.Parse(DocumentXmlBuilder.BuildString(data, schema, compiled)).Root!;

        Assert.Equal(["Объект", "ТЭП"], root.Elements().Select(element => element.Name.LocalName));

        // Тот же файл проходит XSD: порядок совпал со схемой.
        Assert.Empty(Validator.Validate(data, schema).Issues);
    }

    [Fact]
    public void Empty_fields_are_not_written()
    {
        var xml = DocumentXmlBuilder.BuildString("""{"tep":{"area":""}}""", Schema());

        Assert.DoesNotContain("Площадь", xml);
    }

    [Fact]
    public void Dynamic_manifest_section_and_json_arrays_are_serialized_without_enum_mapping()
    {
        var schema = Schema(sectionCode: "explanatorynote");
        var xml = DocumentXmlBuilder.BuildString(
            """{"explanatorynote":{"name":"Имя","rows":["a","b"]}}""",
            schema);
        var root = XDocument.Parse(xml).Root!;
        Assert.Equal("Имя", root.Element(Ns("Объект"))!.Element(Ns("Наименование"))!.Value);
        Assert.Equal(["a", "b"], root.Element(Ns("Объект"))!.Elements(Ns("Строка")).Select(item => item.Value));
    }

    [Fact]
    public void Validation_passes_for_filled_document()
    {
        var result = Validator.Validate("""{"tep":{"area":"1200.5"}}""", Schema());

        Assert.True(result.IsBuilt, result.Error);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Validation_reports_mismatch_with_schema()
    {
        // Каталог разрешает строку в числовом поле схемы — XSD ловит это как ошибку.
        var result = Validator.Validate("""{"tep":{"area":"много"}}""", Schema());

        Assert.True(result.IsBuilt, result.Error);
        // [fix(backend-ci)] Использована перегрузка Assert.Single с предикатом вместо .Where(...) (устраняет warning xUnit2031).
        var issue = Assert.Single(result.Issues, issue => issue.Contour == DocumentContour.Xsd && issue.IsError);
        Assert.Equal("tep.area", issue.Field);
        Assert.Contains("схемой", issue.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Missing_package_is_reported_without_xml()
    {
        var schema = Schema(withPackage: false);

        var result = Validator.Validate("{}", schema);

        Assert.False(result.IsBuilt);
        Assert.Contains("не загружен", result.Error);
    }

    [Fact]
    public void Document_without_schema_is_reported()
    {
        var result = Validator.Validate("{}", schema: null);

        Assert.False(result.IsBuilt);
        Assert.Contains("схемы", result.Error);
    }

    private static XName Ns(string name) => XName.Get(name, "urn:memorandum:note:01.30");

    private static SchemaVersion Schema(bool withPackage = true, string sectionCode = "object")
    {
        var schema = SchemaVersion
            .Register(DocumentKinds.Default, null, "01.30", "Редакция 01.30", TestHelpers.Now, TestHelpers.Now)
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
                SchemaField.Define("object.name", sectionCode, "Наименование", FieldKind.String, false, 1, xmlPath: "/Документ/Объект/Наименование"),
                SchemaField.Define("object.oktmo", sectionCode, "ОКТМО", FieldKind.String, false, 2, xmlPath: "/Документ/Объект/ОКТМО"),
                SchemaField.Define("object.rows", sectionCode, "Строка", FieldKind.String, false, 3, xmlPath: "/Документ/Объект/Строка"),
                SchemaField.Define("tep.area", "tep", "Площадь", FieldKind.Number, false, 4, xmlPath: "/Документ/ТЭП/Площадь"),
            ],
            TestHelpers.Now);

        schema.MarkCompiled("main.xsd", "urn:memorandum:note:01.30", schema.Fields.ToArray(), TestHelpers.Now);

        return schema;
    }
}
