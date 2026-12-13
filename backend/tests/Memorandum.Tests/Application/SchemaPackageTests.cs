using System.IO.Compression;
using System.Text;
using Memorandum.Application.Schemas;

namespace Memorandum.Tests.Application;

/// <summary>Разбор архива комплекта: корневой XSD, каталог полей, компиляция набора схем.</summary>
public sealed class SchemaPackageTests
{
    private const string RootXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.20"
                   elementFormDefault="qualified">
          <xs:include schemaLocation="./common/types.xsd" />
          <xs:element name="Документ" type="xs:string" />
        </xs:schema>
        """;

    private const string TypesXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.20"
                   elementFormDefault="qualified">
          <xs:simpleType name="Код">
            <xs:restriction base="xs:string">
              <xs:maxLength value="20" />
            </xs:restriction>
          </xs:simpleType>
        </xs:schema>
        """;

    private const string GoodManifest = """
        [{ "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Number", "required": true }]
        """;

    [Fact]
    public void Package_is_compiled_and_root_is_found_by_references()
    {
        var archive = SchemaPackage.Read(Archive(("main.xsd", RootXsd), ("common/types.xsd", TypesXsd), ("manifest.json", GoodManifest)));

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Equal("main.xsd", archive.EntryPoint);
        Assert.Equal("urn:memorandum:note:01.20", archive.TargetNamespace);
        // Два XSD и каталог полей: манифест тоже часть комплекта — он входит в хеш версии.
        Assert.Equal(3, archive.Entries.Count);
        Assert.Contains(archive.Entries, entry => entry.Path == "manifest.json" && entry.Kind == Memorandum.Domain.Schemas.SchemaFileKind.Other);
        Assert.Single(archive.Fields);
        Assert.Equal("tep.area", archive.Fields[0].FieldId);
    }

    [Fact]
    public void Catalog_keeps_format_and_order_from_manifest()
    {
        var manifest = """
            [
              { "fieldId": "object.inn", "section": "object", "label": "ИНН", "kind": "String", "format": "inn", "xmlPath": "/Документ/ИНН" },
              { "fieldId": "object.name", "section": "object", "label": "Наименование", "kind": "String", "sortOrder": 5 }
            ]
            """;

        var archive = SchemaPackage.Read(Archive(("main.xsd", RootXsd), ("common/types.xsd", TypesXsd), ("manifest.json", manifest)));

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Equal("inn", archive.Fields[0].Format);
        Assert.Equal("/Документ/ИНН", archive.Fields[0].XmlPath);
        Assert.Equal(1, archive.Fields[0].SortOrder);
        Assert.Equal(5, archive.Fields[1].SortOrder);
    }

    [Fact]
    public void Missing_manifest_blocks_publication()
    {
        var archive = SchemaPackage.Read(Archive(("main.xsd", RootXsd), ("common/types.xsd", TypesXsd)));

        Assert.False(archive.IsValid);
        Assert.Contains("manifest.json", archive.CompileError);
    }

    [Fact]
    public void Unknown_section_is_reported_with_allowed_codes()
    {
        var manifest = """[{ "fieldId": "foo.bar", "section": "foo", "label": "Поле", "kind": "String" }]""";

        var archive = SchemaPackage.Read(Archive(("main.xsd", RootXsd), ("common/types.xsd", TypesXsd), ("manifest.json", manifest)));

        Assert.False(archive.IsValid);
        Assert.Contains("foo", archive.CompileError);
        Assert.Contains("tep", archive.CompileError);
    }

    [Fact]
    public void Unknown_kind_is_reported()
    {
        var manifest = """[{ "fieldId": "tep.area", "section": "tep", "label": "Площадь", "kind": "Slider" }]""";

        var archive = SchemaPackage.Read(Archive(("main.xsd", RootXsd), ("common/types.xsd", TypesXsd), ("manifest.json", manifest)));

        Assert.False(archive.IsValid);
        Assert.Contains("Slider", archive.CompileError);
    }

    [Fact]
    public void Broken_schema_reports_compile_error()
    {
        var broken = RootXsd.Replace("<xs:element name=\"Документ\" type=\"xs:string\" />", "<xs:element name=\"Документ\" type=\"xs:missing\" />");

        var archive = SchemaPackage.Read(Archive(("main.xsd", broken), ("common/types.xsd", TypesXsd), ("manifest.json", GoodManifest)));

        Assert.False(archive.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(archive.CompileError));
    }

    [Fact]
    public void Not_a_zip_is_reported_as_broken_archive()
    {
        var archive = SchemaPackage.Read(Encoding.UTF8.GetBytes("не архив"));

        Assert.False(archive.IsValid);
        Assert.Contains("zip", archive.CompileError);
    }

    [Fact]
    public void Package_without_xsd_is_rejected()
    {
        var archive = SchemaPackage.Read(Archive(("manifest.json", GoodManifest), ("note.xsl", "<xsl:stylesheet/>")));

        Assert.False(archive.IsValid);
        Assert.Contains("XSD", archive.CompileError);
    }

    [Fact]
    public void Xsl_files_are_kept_as_presentation_layer()
    {
        var archive = SchemaPackage.Read(Archive(
            ("main.xsd", RootXsd),
            ("common/types.xsd", TypesXsd),
            ("manifest.json", GoodManifest),
            ("note.xsl", "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" />")));

        Assert.True(archive.IsValid, archive.CompileError);

        var xsl = Assert.Single(archive.Entries, entry => entry.Path == "note.xsl");

        Assert.Equal(Memorandum.Domain.Schemas.SchemaFileKind.Xsl, xsl.Kind);
    }

    [Fact]
    public void Hash_depends_on_content_not_on_order()
    {
        var first = SchemaPackage.Read(Archive(("main.xsd", RootXsd), ("common/types.xsd", TypesXsd), ("manifest.json", GoodManifest)));
        var second = SchemaPackage.Read(Archive(("manifest.json", GoodManifest), ("common/types.xsd", TypesXsd), ("main.xsd", RootXsd)));

        Assert.Equal(SchemaPackage.PackageHash(first.Entries), SchemaPackage.PackageHash(second.Entries));

        var changed = SchemaPackage.Read(Archive(("main.xsd", RootXsd), ("common/types.xsd", TypesXsd), ("manifest.json", GoodManifest.Replace("Площадь", "Площадь застройки"))));

        Assert.NotEqual(SchemaPackage.PackageHash(first.Entries), SchemaPackage.PackageHash(changed.Entries));
    }

    private static byte[] Archive(params (string Path, string Content)[] files)
    {
        using var content = new MemoryStream();

        using (var zip = new ZipArchive(content, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in files)
            {
                var entry = zip.CreateEntry(path);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }

        return content.ToArray();
    }
}
