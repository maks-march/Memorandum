using System.Text.Json;
using System.Text;
using Memorandum.Application.Documents.Xml;
// [fix(backend-ci)] Добавлен using для DocumentKinds.Default (строка 48), иначе сборка тестов падает с CS0103.
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Tests.Application;

public sealed class DocumentXmlReaderTests
{
    [Fact]
    public void Imports_no_namespace_nested_and_repeated_fields_for_dynamic_manifest_section()
    {
        var fields = new[]
        {
            SchemaField.Define("Root.Parent.Name", "customsection", "Имя", FieldKind.String, false, 1, xmlPath: "/Root/Parent/Name"),
            SchemaField.Define("Root.Parent.Row", "customsection", "Строка", FieldKind.String, false, 2, xmlPath: "/Root/Parent/Row"),
        };
        var schemas = new[] { new SchemaReading("01.99", null, fields, "note") };
        var xml = Encoding.UTF8.GetBytes("<Root><Parent><Name>Дом</Name><Row>one</Row><Row>two</Row></Parent></Root>");

        var result = DocumentXmlReader.Read(xml, schemas);

        Assert.True(result.IsValid, result.Error);
        Assert.Equal("01.99", result.DetectedSchemaCode);
        Assert.Equal(2, result.ImportedFields);
        using var json = JsonDocument.Parse(result.DataJson);
        var section = json.RootElement.GetProperty("customsection");
        Assert.Equal("Дом", section.GetProperty("Root").GetProperty("Parent").GetProperty("Name").GetString());
        Assert.Equal(new[] { "one", "two" }, section.GetProperty("Root").GetProperty("Parent").GetProperty("Row").EnumerateArray().Select(item => item.GetString()));
    }

    [Fact]
    public void Xsd_catalog_fill_export_import_round_trip_preserves_nested_repeated_values()
    {
        const string xsd = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Root"><xs:complexType><xs:sequence><xs:element name="Parent"><xs:complexType><xs:sequence>
                <xs:element name="Name" type="xs:string" />
                <xs:element name="Row" type="xs:string" minOccurs="0" maxOccurs="unbounded" />
              </xs:sequence></xs:complexType></xs:element></xs:sequence></xs:complexType></xs:element>
            </xs:schema>
            """;
        var fields = new[]
        {
            SchemaField.Define("Root.Parent.Name", "customsection", "Имя", FieldKind.String, false, 1, xmlPath: "/Root/Parent/Name"),
            SchemaField.Define("Root.Parent.Row", "customsection", "Строка", FieldKind.String, false, 2, xmlPath: "/Root/Parent/Row"),
        };
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "round-trip", "Test", TestHelpers.Now, TestHelpers.Now);
        schema.ReplacePackage([new SchemaPackageFile(SchemaFileKind.Xsd, "schema.xsd", "application/xml", Encoding.UTF8.GetBytes(xsd), TestHelpers.Now)], TestHelpers.Now);
        schema.MarkCompiled("schema.xsd", null, fields, TestHelpers.Now);
        var initial = """{"customsection":{"Root":{"Parent":{"Name":"Дом","Row":["a","b"]}}}}""";

        var xml = Memorandum.Application.Documents.Xml.DocumentXmlBuilder.BuildString(initial, schema);
        var result = DocumentXmlReader.Read(Encoding.UTF8.GetBytes(xml), [new SchemaReading(schema.Code, null, fields, schema.Kind)]);

        Assert.True(result.IsValid, result.Error);
        using var expected = JsonDocument.Parse(initial);
        using var actual = JsonDocument.Parse(result.DataJson);
        Assert.Equal(expected.RootElement.GetProperty("customsection").GetProperty("Root").GetProperty("Parent").GetProperty("Name").GetString(),
            actual.RootElement.GetProperty("customsection").GetProperty("Root").GetProperty("Parent").GetProperty("Name").GetString());
        Assert.Equal(new[] { "a", "b" }, actual.RootElement.GetProperty("customsection").GetProperty("Root").GetProperty("Parent").GetProperty("Row").EnumerateArray().Select(item => item.GetString()));
    }

    [Fact]
    public void Unknown_empty_namespace_root_does_not_match_every_legacy_schema_by_namespace()
    {
        var fields = new[]
        {
            SchemaField.Define("Note.Name", "note", "Имя", FieldKind.String, false, 1, xmlPath: "/Note/Name"),
        };
        var schemas = new[]
        {
            new SchemaReading("01.07", null, fields, "explanatory-note"),
            new SchemaReading("01.06", null, fields, "explanatory-note"),
        };

        var result = DocumentXmlReader.Read(Encoding.UTF8.GetBytes("<Unsupported><Value>x</Value></Unsupported>"), schemas);

        Assert.False(result.IsValid);
        Assert.True(result.UnknownVersion);
        Assert.False(result.KindAmbiguous);
    }

    [Fact]
    public void Imports_attributes_and_uses_root_name_before_namespace_fallback()
    {
        var field = SchemaField.Define("Package.Meta", "package", "Код", FieldKind.String, false, 1, xmlPath: "/Package/@code");
        var schemas = new[] { new SchemaReading("package-v1", "urn:some:namespace", [field], "note") };
        var result = DocumentXmlReader.Read(Encoding.UTF8.GetBytes("<Package xmlns=\"urn:some:namespace\" code=\"X-1\" />"), schemas);
        Assert.True(result.IsValid, result.Error);
        Assert.Equal("package-v1", result.DetectedSchemaCode);
        using var json = JsonDocument.Parse(result.DataJson);
        Assert.Equal("X-1", json.RootElement.GetProperty("package").GetProperty("Package").GetProperty("Meta").GetString());
    }
}
