using System.Text;
using Memorandum.Application.Schemas;
using Memorandum.Domain.Schemas;

namespace Memorandum.Tests.Application;

/// <summary>
/// Разбор схемы документа: компиляция XSD и каталог полей из его структуры.
/// </summary>
/// <remarks>
/// Источник шаблона — только XSD: поля, обязательность, пределы длины, подписи
/// и справочники выводятся из объявлений схемы, поэтому архив и манифест не нужны.
/// </remarks>
public sealed class SchemaPackageTests
{
    private const string NoteXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   targetNamespace="urn:memorandum:note:01.20"
                   elementFormDefault="qualified">
          <xs:element name="Документ">
            <xs:annotation>
              <xs:documentation>Пояснительная записка</xs:documentation>
            </xs:annotation>
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Объект">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="Наименование" type="xs:string" minOccurs="1">
                        <xs:annotation>
                          <xs:documentation>Наименование объекта</xs:documentation>
                        </xs:annotation>
                      </xs:element>
                      <xs:element name="Площадь" type="xs:decimal" minOccurs="0" />
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private const string TypesXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"
                   xmlns:t="urn:memorandum:note:01.21"
                   targetNamespace="urn:memorandum:note:01.21"
                   elementFormDefault="qualified">
          <xs:simpleType name="КатегорияЗемель">
            <xs:restriction base="xs:string">
              <xs:enumeration value="settlement">
                <xs:annotation><xs:documentation>Населённые пункты</xs:documentation></xs:annotation>
              </xs:enumeration>
              <xs:enumeration value="industry">
                <xs:annotation><xs:documentation>Промышленность</xs:documentation></xs:annotation>
              </xs:enumeration>
            </xs:restriction>
          </xs:simpleType>

          <xs:simpleType name="Код">
            <xs:restriction base="xs:string">
              <xs:maxLength value="20" />
            </xs:restriction>
          </xs:simpleType>

          <xs:element name="Записка">
            <xs:annotation><xs:documentation>Пояснительная записка</xs:documentation></xs:annotation>
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Категория" type="t:КатегорияЗемель" />
                <xs:element name="Код" type="t:Код" minOccurs="0" />
                <xs:element name="СНИЛС" type="xs:string" />
                <xs:element name="Дата" type="xs:date" />
                <xs:element name="Признак" type="xs:boolean" />
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    /// <summary>Схема без targetNamespace: так выгружается XSD Минстроя.</summary>
    private const string NoNamespaceXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="Документ">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Номер" type="xs:string" />
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    [Fact]
    public void Schema_without_target_namespace_is_accepted()
    {
        var archive = SchemaPackage.Read(Bytes(NoNamespaceXsd), "note.xsd", null);

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Null(archive.TargetNamespace);
        Assert.Equal("note.xsd", archive.EntryPoint);
        Assert.Single(archive.Fields);
    }

    [Fact]
    public void Catalog_is_built_from_schema_structure()
    {
        var archive = SchemaPackage.Read(Bytes(NoteXsd), "note.xsd", null);

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Equal("urn:memorandum:note:01.20", archive.TargetNamespace);
        Assert.Equal(2, archive.Fields.Count);

        var name = archive.Fields[0];

        // Подпись из xs:documentation, путь в XML — от корня, обязательность — из minOccurs.
        Assert.Equal("Наименование объекта", name.Label);
        Assert.Equal("/Документ/Объект/Наименование", name.XmlPath);
        Assert.True(name.Required);
        // Код раздела — транслитерация имени корня: «Документ» → «dokument».
        Assert.Equal("dokument", name.Section);

        var area = archive.Fields[1];

        Assert.Equal("/Документ/Объект/Площадь", area.XmlPath);
        Assert.False(area.Required);
        Assert.Equal(FieldKind.Number, area.Kind);
    }

    [Fact]
    public void Long_root_documentation_uses_first_short_sentence_as_section_title()
    {
        var documentation = $"Короткая подпись. {new string('д', 540)}";
        var xsd = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Construction">
                <xs:annotation><xs:documentation>{documentation}</xs:documentation></xs:annotation>
                <xs:complexType><xs:sequence><xs:element name="Name" type="xs:string" /></xs:sequence></xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var archive = SchemaPackage.Read(Bytes(xsd), "construction.xsd", null);

        Assert.True(archive.IsValid, archive.CompileError);
        var section = Assert.Single(archive.Sections!);
        Assert.Equal("Короткая подпись.", section.Title);
        Assert.InRange(section.Title.Length, 1, SchemaSection.TitleMaxLength);
    }

    [Fact]
    public void Long_root_documentation_without_short_sentence_uses_element_fallback()
    {
        var documentation = new string('д', 555);
        var xsd = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Construction">
                <xs:annotation><xs:documentation>{documentation}</xs:documentation></xs:annotation>
                <xs:complexType><xs:sequence><xs:element name="Name" type="xs:string" /></xs:sequence></xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var archive = SchemaPackage.Read(Bytes(xsd), "construction.xsd", null);

        Assert.True(archive.IsValid, archive.CompileError);
        var section = Assert.Single(archive.Sections!);
        Assert.Equal("Корневой элемент Construction.", section.Title);
        Assert.InRange(section.Title.Length, 1, SchemaSection.TitleMaxLength);
    }

    [Fact]
    public void Enumerations_of_schema_become_dictionaries()
    {
        var archive = SchemaPackage.Read(Bytes(TypesXsd), "note.xsd", null);

        Assert.True(archive.IsValid, archive.CompileError);

        var category = Assert.Single(archive.Fields, field => field.FieldId.EndsWith("Категория", StringComparison.Ordinal));

        Assert.Equal(FieldKind.Reference, category.Kind);
        Assert.Equal("kategoriyazemel", category.Dictionary);

        var values = archive.DictionariesOrEmpty
            .Where(value => value.Code == "kategoriyazemel")
            .ToArray();

        Assert.Equal(["settlement", "industry"], values.Select(value => value.Value));
        Assert.Equal("Населённые пункты", values[0].Label);

        // Предел длины и формат значения берутся из объявления схемы.
        var code = Assert.Single(archive.Fields, field => field.FieldId.EndsWith("Код", StringComparison.Ordinal));

        Assert.Equal(20, code.MaxLength);
        Assert.False(code.Required);

        Assert.Equal("snils", Assert.Single(archive.Fields, field => field.FieldId.EndsWith("СНИЛС", StringComparison.Ordinal)).Format);
        Assert.Equal(FieldKind.Date, Assert.Single(archive.Fields, field => field.FieldId.EndsWith("Дата", StringComparison.Ordinal)).Kind);
        Assert.Equal(FieldKind.Boolean, Assert.Single(archive.Fields, field => field.FieldId.Equals("Записка.Признак", StringComparison.Ordinal)).Kind);
    }

    [Fact]
    public void Section_title_comes_from_root_label()
    {
        var archive = SchemaPackage.Read(Bytes(TypesXsd), "note.xsd", null);

        var section = Assert.Single(archive.Sections ?? []);

        Assert.Equal("Пояснительная записка", section.Title);
        Assert.All(archive.Fields, field => Assert.Equal(section.Code, field.Section));
    }

    [Fact]
    public void Unknown_root_section_keeps_whole_catalog_with_warning()
    {
        var archive = SchemaPackage.Read(Bytes(NoteXsd), "note.xsd", "НетТакого");

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Equal(2, archive.Fields.Count);
        Assert.Contains(archive.WarningsOrEmpty, warning => warning.Contains("НетТакого", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_requested_root_is_read()
    {
        var xsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Первый">
                <xs:complexType>
                  <xs:sequence><xs:element name="А" type="xs:string" /></xs:sequence>
                </xs:complexType>
              </xs:element>
              <xs:element name="Второй">
                <xs:complexType>
                  <xs:sequence><xs:element name="Б" type="xs:string" /></xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var archive = SchemaPackage.Read(Bytes(xsd), "two.xsd", "Второй");

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Equal("Второй.Б", Assert.Single(archive.Fields).FieldId);
    }

    [Fact]
    public void Broken_schema_is_rejected_with_compile_error()
    {
        var xsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Документ" type="НетТакого" />
            </xs:schema>
            """;

        var archive = SchemaPackage.Read(Bytes(xsd), "broken.xsd", null);

        Assert.False(archive.IsValid);
        Assert.Equal(Memorandum.Domain.Common.ErrorCodes.SchemaCompileFailed, archive.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(archive.CompileError));
        Assert.Contains("Некорректная XML-схема", archive.CompileError);
        Assert.DoesNotContain("not declared", archive.CompileError, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(archive.CompileDiagnostic));
    }

    [Fact]
    public void Empty_file_is_rejected()
    {
        var archive = SchemaPackage.Read([], "empty.xsd", null);

        Assert.False(archive.IsValid);
        Assert.Contains("пуст", archive.CompileError);
    }

    [Fact]
    public void Too_large_file_is_rejected_with_code()
    {
        var archive = SchemaPackage.Read(new byte[SchemaPackage.MaxFileBytes + 1], "huge.xsd", null);

        Assert.False(archive.IsValid);
        Assert.Equal(Memorandum.Domain.Common.ErrorCodes.FileTooLarge, archive.ErrorCode);
    }

    [Fact]
    public void Hash_depends_on_content_not_on_name()
    {
        var first = SchemaPackage.Read(Bytes(NoteXsd), "first.xsd", null);
        var second = SchemaPackage.Read(Bytes(NoteXsd), "second.xsd", null);
        var changed = SchemaPackage.Read(Bytes(NoteXsd.Replace("Площадь", "Площадь застройки", StringComparison.Ordinal)), "first.xsd", null);

        Assert.NotEqual(first.PackageHash, second.PackageHash);
        Assert.NotEqual(first.PackageHash, changed.PackageHash);
        Assert.Equal(64, first.PackageHash.Length);
    }

    [Fact]
    public void Stored_schema_is_read_back()
    {
        var stored = SchemaPackage.Read(Bytes(NoteXsd), "note.xsd", null)
            .Entries
            .ToArray();

        var archive = SchemaPackage.Read(stored);

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Equal(2, archive.Fields.Count);
    }

    [Fact]
    public void Catalog_is_limited_by_field_count()
    {
        // Схема шире предела каталога: лишние поля не сохраняются, администратор видит замечание.
        var builder = new StringBuilder();
        builder.Append("""
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Документ">
                <xs:complexType>
                  <xs:sequence>
            """);

        for (var index = 0; index < SchemaPackage.MaxFields + 50; index++)
            builder.Append($"<xs:element name=\"Поле{index}\" type=\"xs:string\" />");

        builder.Append("""
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """);

        var archive = SchemaPackage.Read(Bytes(builder.ToString()), "wide.xsd", null);

        Assert.True(archive.IsValid, archive.CompileError);
        Assert.Null(archive.TargetNamespace);
        Assert.Equal(SchemaPackage.MaxFields, archive.Fields.Count);
        Assert.Contains(archive.WarningsOrEmpty, warning => warning.Contains("обрезан", StringComparison.Ordinal));
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
