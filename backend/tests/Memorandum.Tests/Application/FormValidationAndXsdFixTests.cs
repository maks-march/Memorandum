using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Memorandum.Application.Documents;
using Memorandum.Application.Documents.Xml;
using Memorandum.Application.Schemas;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Tests.Application;

/// <summary>
/// [fix(form-validation)] Регрессионные тесты по исправлениям каталога XSD, справочников,
/// веток xs:choice, сроков строительства, координат, ценовой зоны и повторяющихся блоков.
/// </summary>
public sealed class FormValidationAndXsdFixTests
{
    private static readonly DocumentXmlValidator XmlValidator = new(new SchemaSetCache());

    /// <summary>Компактная XSD, воспроизводящая ключевые паттерны схемы 01.07 (ExplanatoryNoteEstimate-4_01).</summary>
    private const string Schema0107PatternXsd = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:attribute name="ElectronicBudgetObjectCode">
            <xs:simpleType>
              <xs:restriction base="xs:string">
                <xs:pattern value="[0-9]{18}" />
              </xs:restriction>
            </xs:simpleType>
          </xs:attribute>

          <xs:simpleType name="string200">
            <xs:restriction base="xs:string">
              <xs:maxLength value="200" />
            </xs:restriction>
          </xs:simpleType>

          <xs:simpleType name="tConstructionType">
            <xs:restriction base="xs:integer">
              <xs:enumeration value="1" />
              <xs:enumeration value="2" />
            </xs:restriction>
          </xs:simpleType>

          <xs:simpleType name="tFireDangerCategory">
            <xs:restriction base="xs:string">
              <xs:enumeration value="А" />
              <xs:enumeration value="Б" />
            </xs:restriction>
          </xs:simpleType>

          <xs:simpleType name="tResponsibilityLevel">
            <xs:restriction base="xs:string">
              <xs:enumeration value="повышенный" />
              <xs:enumeration value="нормальный" />
            </xs:restriction>
          </xs:simpleType>

          <xs:complexType name="tCoordinates">
            <xs:sequence>
              <xs:element name="Latitude" type="xs:decimal" />
              <xs:element name="Longitude" type="xs:decimal" />
            </xs:sequence>
          </xs:complexType>

          <xs:complexType name="tObjectAddress">
            <xs:sequence>
              <xs:element name="Region" type="xs:string" />
              <xs:element name="Coordinates" type="tCoordinates" minOccurs="0" />
              <xs:element name="PriceZone" minOccurs="0">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="SubRegionCode" type="string200" />
                    <xs:element name="SubRegionName" type="string200" />
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:sequence>
          </xs:complexType>

          <xs:complexType name="tConstructionDates">
            <xs:sequence>
              <xs:element name="BeginDate" type="xs:date" minOccurs="0" />
              <xs:element name="EndDate" type="xs:date" />
              <xs:element name="OperationDate" type="xs:date" />
            </xs:sequence>
          </xs:complexType>

          <xs:complexType name="tMainTEI">
            <xs:sequence>
              <xs:element name="Name" type="xs:string" />
              <xs:element name="Value" type="xs:string" />
              <xs:element name="UnitCost" type="xs:decimal" />
            </xs:sequence>
          </xs:complexType>

          <xs:complexType name="tObjectPart">
            <xs:sequence>
              <xs:element name="ObjectName" type="xs:string" />
              <xs:element name="ObjectAddress" type="tObjectAddress" />
            </xs:sequence>
          </xs:complexType>

          <xs:complexType name="tNonIndustrialObject">
            <xs:sequence>
              <xs:element name="Name" type="xs:string" />
              <xs:element name="ConstructionType" type="tConstructionType" />
              <xs:element name="ConstructionDates" type="tConstructionDates" minOccurs="0" />
              <xs:element name="Address" type="tObjectAddress" />
              <xs:element name="MainTEI" type="tMainTEI" maxOccurs="unbounded" />
              <xs:choice>
                <xs:sequence minOccurs="0">
                  <xs:element name="FireDangerCategory" type="tFireDangerCategory" minOccurs="0" />
                  <xs:element name="ResponsibilityLevel" type="tResponsibilityLevel" minOccurs="0" />
                </xs:sequence>
                <xs:element name="ObjectParts" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="ObjectPart" type="tObjectPart" maxOccurs="unbounded" />
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
              </xs:choice>
            </xs:sequence>
            <xs:attribute ref="ElectronicBudgetObjectCode" use="optional" />
          </xs:complexType>

          <xs:complexType name="tIndustrialObject">
            <xs:sequence>
              <xs:element name="Name" type="xs:string" />
              <xs:element name="ConstructionType" type="tConstructionType" />
              <xs:element name="Address" type="tObjectAddress" />
              <xs:element name="MainTEI" type="tMainTEI" />
            </xs:sequence>
          </xs:complexType>

          <xs:complexType name="tLinearObject">
            <xs:sequence>
              <xs:element name="Name" type="xs:string" />
              <xs:element name="ConstructionType" type="tConstructionType" />
              <xs:element name="ConstructionDates" type="tConstructionDates" minOccurs="0" />
              <xs:element name="Address" type="tObjectAddress" />
              <xs:element name="MainTEI" type="tMainTEI" />
            </xs:sequence>
          </xs:complexType>

          <xs:element name="Construction">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="Meta">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="File">
                        <xs:complexType>
                          <xs:sequence>
                            <xs:element name="Type">
                              <xs:simpleType>
                                <xs:restriction base="xs:string">
                                  <xs:enumeration value="ПЗ" />
                                </xs:restriction>
                              </xs:simpleType>
                            </xs:element>
                            <xs:element name="Version" default="4.01">
                              <xs:simpleType>
                                <xs:restriction base="xs:decimal">
                                  <xs:fractionDigits value="2" />
                                </xs:restriction>
                              </xs:simpleType>
                            </xs:element>
                          </xs:sequence>
                        </xs:complexType>
                      </xs:element>
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
                <xs:element name="ObjectDescription">
                  <xs:complexType>
                    <xs:choice>
                      <xs:element name="NonIndustrialObject" type="tNonIndustrialObject" />
                      <xs:element name="IndustrialObject" type="tIndustrialObject" />
                      <xs:element name="LinearObject" type="tLinearObject" />
                    </xs:choice>
                  </xs:complexType>
                </xs:element>
                <xs:element name="Legal" minOccurs="0">
                  <xs:complexType>
                    <xs:sequence>
                      <xs:element name="Type">
                        <xs:simpleType>
                          <xs:restriction base="xs:string">
                            <xs:enumeration value="ГСН" />
                            <xs:enumeration value="ОСН" />
                          </xs:restriction>
                        </xs:simpleType>
                      </xs:element>
                    </xs:sequence>
                  </xs:complexType>
                </xs:element>
                <xs:element name="ExportDateTime" type="xs:dateTime" />
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private static (SchemaVersion Schema, SchemaPackageArchive Package, CompiledSchema Compiled) CompilePattern()
    {
        var bytes = Encoding.UTF8.GetBytes(Schema0107PatternXsd);
        var package = SchemaPackage.Read(bytes, "ExplanatoryNoteEstimate-4_01.xsd", null);
        Assert.True(package.IsValid, package.CompileError);

        var schema = SchemaVersion
            .Register(DocumentKinds.Default, null, "01.07", "Редакция 01.07", TestHelpers.Now, TestHelpers.Now)
            .WithId(701);
        schema.ReplacePackage(
            [new Memorandum.Domain.Schemas.SchemaPackageFile(SchemaFileKind.Xsd, "ExplanatoryNoteEstimate-4_01.xsd", "application/xml", bytes, TestHelpers.Now)],
            TestHelpers.Now);
        schema.MarkCompiled(package.EntryPoint, package.TargetNamespace, package.Fields, TestHelpers.Now, sections: package.Sections);

        var compiled = CompiledSchema.Compile(schema);
        Assert.NotNull(compiled);
        return (schema, package, compiled);
    }

    [Fact]
    public void Catalog_disambiguates_anonymous_enums_sets_bounds_version_kind_and_ref_attributes()
    {
        var (_, package, compiled) = CompilePattern();

        var fileType = Assert.Single(package.Fields, f => f.XmlPath == "/Construction/Meta/File/Type");
        var legalType = Assert.Single(package.Fields, f => f.XmlPath == "/Construction/Legal/Type");
        Assert.NotNull(fileType.Dictionary);
        Assert.NotNull(legalType.Dictionary);
        Assert.NotEqual(fileType.Dictionary, legalType.Dictionary);

        var dictionaries = package.Dictionaries ?? [];
        var fileDictValues = dictionaries.Where(d => d.Code == fileType.Dictionary).Select(d => d.Value).ToArray();
        var legalDictValues = dictionaries.Where(d => d.Code == legalType.Dictionary).Select(d => d.Value).ToArray();
        Assert.Equal(["ПЗ"], fileDictValues);
        Assert.Equal(["ГСН", "ОСН"], legalDictValues);

        // Номер версии схемы должен классифицироваться как текст, а не числовой счётчик.
        var versionField = Assert.Single(package.Fields, f => f.XmlPath == "/Construction/Meta/File/Version");
        Assert.Equal(FieldKind.String, versionField.Kind);
        Assert.Equal("4.01", compiled.DefaultValues["/Construction/Meta/File/Version"]);

        // ExportDateTime -> format="datetime".
        var exportDt = Assert.Single(package.Fields, f => f.XmlPath == "/Construction/ExportDateTime");
        Assert.Equal("datetime", exportDt.Format);

        // Координаты получают границы -90..90 и -180..180.
        var lat = Assert.Single(package.Fields, f => f.XmlPath == "/Construction/ObjectDescription/NonIndustrialObject/Address/Coordinates/Latitude");
        var lon = Assert.Single(package.Fields, f => f.XmlPath == "/Construction/ObjectDescription/NonIndustrialObject/Address/Coordinates/Longitude");
        Assert.Equal(-90m, lat.Min);
        Assert.Equal(90m, lat.Max);
        Assert.Equal(-180m, lon.Min);
        Assert.Equal(180m, lon.Max);

        // ref-атрибут ElectronicBudgetObjectCode индексируется без null-имени и без дублей.
        var ebAttr = Assert.Single(package.Fields, f => f.XmlPath == "/Construction/ObjectDescription/NonIndustrialObject/@ElectronicBudgetObjectCode");
        Assert.Equal(FieldKind.String, ebAttr.Kind);

        // Повторяющиеся пути индексируются в CompiledSchema, включая переиспользуемые типы в других ветках.
        Assert.Contains("/Construction/ObjectDescription/NonIndustrialObject/MainTEI", compiled.RepeatablePaths);
        Assert.Contains("/Construction/ObjectDescription/NonIndustrialObject/ObjectParts/ObjectPart", compiled.RepeatablePaths);
        Assert.True(compiled.RequiredChildren.ContainsKey("/Construction/ObjectDescription/IndustrialObject/Address/PriceZone"));
    }

    [Fact]
    public void Dictionary_rules_validate_each_field_against_its_own_dictionary_and_accept_valid_enums()
    {
        var (schema, package, compiled) = CompilePattern();
        var dicts = (package.Dictionaries ?? [])
            .GroupBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlySet<string>)g.Select(i => i.Value).ToHashSet(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

        const string validJson = """
            {
              "construction": {
                "Meta": { "File": { "Type": "ПЗ", "Version": "01.07" } },
                "ObjectDescription": {
                  "NonIndustrialObject": {
                    "Name": "Жилой дом",
                    "ConstructionType": "2",
                    "Address": { "Region": "66" },
                    "MainTEI": [{ "Name": "Площадь", "Value": "1000", "UnitCost": "120" }],
                    "FireDangerCategory": "Б",
                    "ResponsibilityLevel": "повышенный"
                  }
                },
                "Legal": { "Type": "ГСН" },
                "ExportDateTime": "2026-12-24T12:00:00"
              }
            }
            """;

        var context = DocumentContext.Create(null, validJson, schema, activeObjectKind: ObjectKind.NonIndustrial);
        var issues = DocumentRuleSet.Inspect(context, schema, dicts, compiled).ToArray();
        Assert.DoesNotContain(issues, i => i.Code == DocumentIssueCodes.DictionaryValue);

        // Подставим значение из чужого словаря («ГСН» в Meta.File.Type) -> должна быть ошибка словаря.
        var wrongDictJson = validJson.Replace("\"Type\": \"ПЗ\"", "\"Type\": \"ГСН\"");
        var wrongContext = DocumentContext.Create(null, wrongDictJson, schema, activeObjectKind: ObjectKind.NonIndustrial);
        var wrongIssues = DocumentRuleSet.Inspect(wrongContext, schema, dicts, compiled).ToArray();
        Assert.Contains(wrongIssues, i => i.Code == DocumentIssueCodes.DictionaryValue && i.Field == "Construction.Meta.File.Type");
    }

    [Fact]
    public void Construction_dates_chronology_and_exclusive_object_parts_rules_catch_errors()
    {
        var (schema, package, compiled) = CompilePattern();
        var dicts = (package.Dictionaries ?? [])
            .GroupBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlySet<string>)g.Select(i => i.Value).ToHashSet(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

        const string invalidJson = """
            {
              "construction": {
                "Meta": { "File": { "Type": "ПЗ", "Version": "01.07" } },
                "ObjectDescription": {
                  "NonIndustrialObject": {
                    "Name": "Жилой дом",
                    "ConstructionType": "1",
                    "ConstructionDates": {
                      "BeginDate": "2026-12-21",
                      "EndDate": "2026-12-20",
                      "OperationDate": "2026-12-15"
                    },
                    "Address": { "Region": "66" },
                    "MainTEI": [{ "Name": "Площадь", "Value": "1000", "UnitCost": "120" }],
                    "FireDangerCategory": "Б",
                    "ObjectParts": {
                      "ObjectPart": [{ "ObjectName": "Корпус 1", "ObjectAddress": { "Region": "66" } }]
                    }
                  }
                },
                "ExportDateTime": "2026-12-24"
              }
            }
            """;

        var context = DocumentContext.Create(null, invalidJson, schema, activeObjectKind: ObjectKind.NonIndustrial);
        var issues = DocumentRuleSet.Inspect(context, schema, dicts, compiled).ToArray();

        Assert.Contains(issues, i => i.Field == "Construction.ObjectDescription.NonIndustrialObject.ConstructionDates.EndDate");
        Assert.Contains(issues, i => i.Field == "Construction.ObjectDescription.NonIndustrialObject.ConstructionDates.OperationDate");
        Assert.Contains(issues, i => i.Code == DocumentIssueCodes.MutuallyExclusive);
    }

    [Fact]
    public void Field_validation_filters_inactive_choice_branches_checks_coordinates_and_partial_price_zone()
    {
        var (schema, _, compiled) = CompilePattern();

        // IndustrialObject и LinearObject не заполнены -> при ObjectKind.NonIndustrial их обязательные поля не должны ругаться.
        // Широта = 123 вне диапазона, а PriceZone заполнена наполовину ("00" без SubRegionName).
        const string json = """
            {
              "construction": {
                "Meta": { "File": { "Type": "ПЗ", "Version": "01.07" } },
                "ObjectDescription": {
                  "NonIndustrialObject": {
                    "Name": "Жилой дом",
                    "ConstructionType": "1",
                    "Address": {
                      "Region": "66",
                      "Coordinates": { "Latitude": "123", "Longitude": "60.6" },
                      "PriceZone": { "SubRegionCode": "00", "SubRegionName": "" }
                    },
                    "MainTEI": [{ "Name": "Площадь", "Value": "1000", "UnitCost": "120" }]
                  }
                },
                "ExportDateTime": "2026-12-24"
              }
            }
            """;

        var issues = DocumentCheckRules.Inspect(
            json,
            schema,
            only: null,
            activeObjectKind: ObjectKind.NonIndustrial,
            compiled: compiled);

        Assert.DoesNotContain(issues, i => i.Field is not null && i.Field.Contains(".IndustrialObject.", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(issues, i => i.Field is not null && i.Field.Contains(".LinearObject.", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, i => i.Code == DocumentIssueCodes.ValueOutOfRange && i.Field is not null && i.Field.EndsWith(".Latitude", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(issues, i => i.Code == DocumentIssueCodes.RequiredMissing && i.Field is not null && i.Field.EndsWith(".SubRegionName", StringComparison.OrdinalIgnoreCase));

        // Полностью пустой PriceZone и валидные координаты дают 0 ошибок.
        const string cleanJson = """
            {
              "construction": {
                "Meta": { "File": { "Type": "ПЗ", "Version": "01.07" } },
                "ObjectDescription": {
                  "NonIndustrialObject": {
                    "Name": "Жилой дом",
                    "ConstructionType": "1",
                    "Address": {
                      "Region": "66",
                      "Coordinates": { "Latitude": "56.8389", "Longitude": "60.6057" },
                      "PriceZone": { "SubRegionCode": "", "SubRegionName": "" }
                    },
                    "MainTEI": [{ "Name": "Площадь", "Value": "1000", "UnitCost": "120" }]
                  }
                },
                "ExportDateTime": "2026-12-24"
              }
            }
            """;

        var cleanIssues = DocumentCheckRules.Inspect(
            cleanJson,
            schema,
            only: null,
            activeObjectKind: ObjectKind.NonIndustrial,
            compiled: compiled);
        Assert.DoesNotContain(cleanIssues, i => i.IsError);
    }

    [Fact]
    public void Repeatable_blocks_choice_filtering_and_datetime_round_trip_validate_against_xsd()
    {
        var (schema, _, compiled) = CompilePattern();

        // В JSON присутствуют 2 элемента MainTEI, 2 элемента ObjectPart, атрибут @ElectronicBudgetObjectCode,
        // короткая дата в ExportDateTime И "мусор" в неактивной ветке IndustrialObject (не должен попасть в XML).
        const string dataJson = """
            {
              "construction": {
                "Meta": { "File": { "Type": "ПЗ", "Version": "01.07" } },
                "ObjectDescription": {
                  "NonIndustrialObject": {
                    "@ElectronicBudgetObjectCode": "123456789012345678",
                    "Name": "Жилой комплекс",
                    "ConstructionType": "1",
                    "ConstructionDates": {
                      "BeginDate": "2026-07-01",
                      "EndDate": "2028-12-20",
                      "OperationDate": "2029-03-01"
                    },
                    "Address": {
                      "Region": "66",
                      "Coordinates": { "Latitude": "56.8389", "Longitude": "60.6057" },
                      "PriceZone": { "SubRegionCode": "66-01", "SubRegionName": "Зона 1" }
                    },
                    "MainTEI": [
                      { "Name": "Общая площадь", "Value": "12500", "UnitCost": "85000.50" },
                      { "Name": "Строительный объём", "Value": "42000", "UnitCost": "18500.00" }
                    ],
                    "ObjectParts": {
                      "ObjectPart": [
                        { "ObjectName": "Корпус 1", "ObjectAddress": { "Region": "66" } },
                        { "ObjectName": "Корпус 2", "ObjectAddress": { "Region": "66" } }
                      ]
                    }
                  },
                  "IndustrialObject": {
                    "Name": "Старый черновик неактивной ветки"
                  }
                },
                "ExportDateTime": "2026-12-24"
              }
            }
            """;

        var xml = DocumentXmlBuilder.BuildString(dataJson, schema, compiled, ObjectKind.NonIndustrial);
        var root = XDocument.Parse(xml).Root!;
        var objDesc = root.Element("ObjectDescription")!;
        Assert.NotNull(objDesc.Element("NonIndustrialObject"));
        Assert.Null(objDesc.Element("IndustrialObject"));

        var nonInd = objDesc.Element("NonIndustrialObject")!;
        Assert.Equal("123456789012345678", nonInd.Attribute("ElectronicBudgetObjectCode")?.Value);
        Assert.Equal(2, nonInd.Elements("MainTEI").Count());
        Assert.Equal(2, nonInd.Element("ObjectParts")!.Elements("ObjectPart").Count());
        Assert.Equal("2026-12-24T00:00:00", root.Element("ExportDateTime")!.Value);

        // XSD-валидация собранного XML проходит с 0 замечаний.
        var xsdResult = XmlValidator.Validate(dataJson, schema, ObjectKind.NonIndustrial);
        Assert.True(xsdResult.IsBuilt, xsdResult.Error);
        Assert.Empty(xsdResult.Issues);

        // Round-trip импорт через DocumentXmlReader восстанавливает массивы и проходит повторную XSD-валидацию.
        var readResult = DocumentXmlReader.Read(
            Encoding.UTF8.GetBytes(xml),
            [new SchemaReading(schema.Code, schema.TargetNamespace, schema.Fields.ToArray(), schema.Kind)]);
        Assert.True(readResult.IsValid, readResult.Error);

        using var parsed = JsonDocument.Parse(readResult.DataJson);
        var importedNonInd = parsed.RootElement
            .GetProperty("construction")
            .GetProperty("Construction")
            .GetProperty("ObjectDescription")
            .GetProperty("NonIndustrialObject");
        Assert.Equal(JsonValueKind.Array, importedNonInd.GetProperty("MainTEI").ValueKind);
        Assert.Equal(2, importedNonInd.GetProperty("MainTEI").GetArrayLength());
        Assert.Equal(2, importedNonInd.GetProperty("ObjectParts").GetProperty("ObjectPart").GetArrayLength());

        var revalidated = XmlValidator.Validate(readResult.DataJson, schema, ObjectKind.NonIndustrial);
        Assert.True(revalidated.IsBuilt, revalidated.Error);
        Assert.Empty(revalidated.Issues);
    }

    [Fact]
    public void Generic_choice_specs_mixed_content_deep_groups_and_spec_rules_work_without_hardcoding()
    {
        const string extendedXsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:simpleType name="string500">
                <xs:restriction base="xs:normalizedString">
                  <xs:maxLength value="500" />
                </xs:restriction>
              </xs:simpleType>
              <xs:simpleType name="tEmail">
                <xs:restriction base="xs:normalizedString" />
              </xs:simpleType>
              <xs:simpleType name="tGUID">
                <xs:restriction base="xs:string">
                  <xs:pattern value="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}" />
                </xs:restriction>
              </xs:simpleType>
              <xs:complexType name="tTextBlockWithLinks" mixed="true">
                <xs:sequence>
                  <xs:element name="GUID" type="tGUID" minOccurs="0" maxOccurs="unbounded" />
                </xs:sequence>
              </xs:complexType>
              <xs:complexType name="tCell" mixed="true">
                <xs:sequence>
                  <xs:element name="GUID" type="tGUID" minOccurs="0" maxOccurs="unbounded" />
                </xs:sequence>
                <xs:attribute name="align" use="optional">
                  <xs:simpleType>
                    <xs:restriction base="xs:string">
                      <xs:enumeration value="left" />
                      <xs:enumeration value="right" />
                    </xs:restriction>
                  </xs:simpleType>
                </xs:attribute>
              </xs:complexType>
              <xs:element name="Construction">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="DeepContainer" minOccurs="0">
                      <xs:complexType>
                        <xs:sequence>
                          <xs:element name="VeryLongIntermediateSegmentNameForTestingTruncation">
                            <xs:complexType>
                              <xs:sequence>
                                <xs:element name="TechnicalEconomicIndicatorsSegmentName">
                                  <xs:complexType>
                                    <xs:sequence>
                                      <xs:element name="Country" type="string500" minOccurs="0" />
                                      <xs:element name="Email" type="tEmail" minOccurs="0" />
                                      <xs:element name="Num" type="xs:positiveInteger" minOccurs="0" />
                                      <xs:element name="SourceRatio" type="xs:double" minOccurs="0" />
                                    </xs:sequence>
                                  </xs:complexType>
                                </xs:element>
                              </xs:sequence>
                            </xs:complexType>
                          </xs:element>
                        </xs:sequence>
                      </xs:complexType>
                    </xs:element>
                    <xs:element name="FinanceSource" minOccurs="0">
                      <xs:complexType>
                        <xs:choice maxOccurs="unbounded">
                          <xs:element name="BudgetSource" minOccurs="1">
                            <xs:annotation><xs:documentation>Бюджетное финансирование</xs:documentation></xs:annotation>
                            <xs:complexType>
                              <xs:sequence>
                                <xs:element name="SourceRatio" type="xs:double" />
                              </xs:sequence>
                            </xs:complexType>
                          </xs:element>
                          <xs:element name="PrivateSource" minOccurs="1">
                            <xs:annotation><xs:documentation>Внебюджетное финансирование</xs:documentation></xs:annotation>
                            <xs:complexType>
                              <xs:sequence>
                                <xs:element name="SourceRatio" type="xs:double" />
                              </xs:sequence>
                            </xs:complexType>
                          </xs:element>
                        </xs:choice>
                      </xs:complexType>
                    </xs:element>
                    <xs:element name="Owner" minOccurs="0">
                      <xs:complexType>
                        <xs:choice>
                          <xs:element name="Organization">
                            <xs:annotation><xs:documentation>Российское юридическое лицо</xs:documentation></xs:annotation>
                            <xs:complexType>
                              <xs:sequence>
                                <xs:element name="FullName" type="xs:string" />
                              </xs:sequence>
                            </xs:complexType>
                          </xs:element>
                          <xs:element name="ForeignOrganization">
                            <xs:annotation><xs:documentation>Иностранное юридическое лицо</xs:documentation></xs:annotation>
                            <xs:complexType>
                              <xs:sequence>
                                <xs:element name="OrgFullName" type="xs:string" />
                              </xs:sequence>
                            </xs:complexType>
                          </xs:element>
                        </xs:choice>
                      </xs:complexType>
                    </xs:element>
                    <xs:element name="ProjectDocument" minOccurs="0" maxOccurs="unbounded">
                      <xs:complexType>
                        <xs:sequence>
                          <xs:element name="File">
                            <xs:complexType>
                              <xs:sequence>
                                <xs:element name="FileName" type="xs:string" />
                              </xs:sequence>
                            </xs:complexType>
                          </xs:element>
                        </xs:sequence>
                      </xs:complexType>
                    </xs:element>
                    <xs:element name="DesignerNote" minOccurs="0">
                      <xs:complexType>
                        <xs:sequence>
                          <xs:element name="Text" type="tTextBlockWithLinks" minOccurs="0" maxOccurs="unbounded" />
                          <xs:element name="Cell" type="tCell" minOccurs="0" maxOccurs="unbounded" />
                        </xs:sequence>
                      </xs:complexType>
                    </xs:element>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var bytes = Encoding.UTF8.GetBytes(extendedXsd);
        var archive = SchemaPackage.Read(bytes, "ExplanatoryNoteEstimate-4_01.xsd", null);
        Assert.True(archive.IsValid, archive.CompileError);

        // 1. Глубокие поля с parentFieldId > 100 НЕ отбрасываются; string500 -> String; tEmail -> format="email"; positiveInteger -> min=1; SourceRatio -> 0..100.
        var country = Assert.Single(archive.Fields, f => f.XmlPath!.EndsWith("/Country", StringComparison.Ordinal));
        Assert.Equal(FieldKind.String, country.Kind);
        Assert.Equal(500, country.MaxLength);
        Assert.True(country.Group!.Length <= SchemaField.GroupMaxLength);

        var email = Assert.Single(archive.Fields, f => f.XmlPath!.EndsWith("/Email", StringComparison.Ordinal));
        Assert.Equal("email", email.Format);

        var num = Assert.Single(archive.Fields, f => f.XmlPath!.EndsWith("/Num", StringComparison.Ordinal));
        Assert.Equal(1m, num.Min);

        var ratio = Assert.Single(archive.Fields, f => f.XmlPath!.EndsWith("/TechnicalEconomicIndicatorsSegmentName/SourceRatio", StringComparison.Ordinal));
        Assert.Equal(0m, ratio.Min);
        Assert.Equal(100m, ratio.Max);

        // 2. mixed="true" элементы получают поля #text.
        Assert.Contains(archive.Fields, f => f.XmlPath == "/Construction/DesignerNote/Text/#text" && f.Kind == FieldKind.Text);
        Assert.Contains(archive.Fields, f => f.XmlPath == "/Construction/DesignerNote/Cell/#text" && f.Kind == FieldKind.Text);

        var schema = SchemaVersion
            .Register(DocumentKinds.Default, null, "01.99", "Редакция 01.99", TestHelpers.Now, TestHelpers.Now)
            .WithId(99);
        schema.ReplacePackage(
            [new Memorandum.Domain.Schemas.SchemaPackageFile(SchemaFileKind.Xsd, "ExplanatoryNoteEstimate-4_01.xsd", "application/xml", bytes, TestHelpers.Now)],
            TestHelpers.Now);
        schema.Publish(
            archive.PackageHash,
            [new SchemaFile(SchemaFileKind.Xsd, "ExplanatoryNoteEstimate-4_01.xsd", "ExplanatoryNoteEstimate-4_01.xsd", bytes.Length, archive.PackageHash, null)],
            archive.Fields.ToArray(),
            TestHelpers.Now);
        schema.MarkCompiled("ExplanatoryNoteEstimate-4_01.xsd", archive.TargetNamespace, archive.Fields.ToArray(), TestHelpers.Now, sections: archive.Sections);

        var compiled = CompiledSchema.Compile(schema)!;

        // 3. Повторяемый xs:choice (FinanceSource) помечает свои дочерние ветки в RepeatablePaths,
        // а ChoiceSpecs хранит и повторяемый, и одиночный choice с подписями из XSD.
        Assert.Contains("/Construction/FinanceSource/BudgetSource", compiled.RepeatablePaths);
        Assert.Contains("/Construction/FinanceSource/PrivateSource", compiled.RepeatablePaths);
        var ownerChoice = Assert.Single(compiled.ChoiceSpecs, g => g.ParentPath == "/Construction/Owner");
        Assert.False(ownerChoice.Repeatable);
        Assert.Equal(2, ownerChoice.Branches.Count);
        Assert.Contains("Российское юридическое лицо", ownerChoice.Branches[0].Label);

        // 4. Сборка XML добавляет xmlns:xsi и xsi:noNamespaceSchemaLocation, сохраняет mixed-текст + GUID + @align
        // и проходит XSD + round-trip DocumentXmlReader.
        const string validData = """
            {
              "construction": {
                "FinanceSource": {
                  "BudgetSource": [{ "SourceRatio": 70 }],
                  "PrivateSource": [{ "SourceRatio": 30 }]
                },
                "Owner": {
                  "Organization": { "FullName": "ООО Строй" }
                },
                "ProjectDocument": [
                  { "File": { "FileName": "smeta-1.pdf" } },
                  { "File": { "FileName": "smeta-2.pdf" } }
                ],
                "DesignerNote": {
                  "Text": [{ "#text": "Пояснение к расчёту.", "GUID": "11111111-1111-4111-8111-111111111111" }],
                  "Cell": [{ "@align": "right", "#text": "951.60" }]
                }
              }
            }
            """;

        var xml = DocumentXmlBuilder.BuildString(validData, schema, compiled);
        var root = XDocument.Parse(xml).Root!;
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        Assert.Equal("ExplanatoryNoteEstimate-4_01.xsd", root.Attribute(xsi + "noNamespaceSchemaLocation")?.Value);
        Assert.Contains("Пояснение к расчёту.", root.Element("DesignerNote")!.Element("Text")!.Value);
        Assert.Equal("right", root.Element("DesignerNote")!.Element("Cell")!.Attribute("align")?.Value);
        Assert.Equal("951.60", root.Element("DesignerNote")!.Element("Cell")!.Value);

        var xsdCheck = XmlValidator.Validate(validData, schema);
        Assert.True(xsdCheck.IsBuilt, xsdCheck.Error);
        Assert.Empty(xsdCheck.Issues);

        var readBack = DocumentXmlReader.Read(
            Encoding.UTF8.GetBytes(xml),
            [new SchemaReading(schema.Code, schema.TargetNamespace, schema.Fields.ToArray(), schema.Kind)]);
        Assert.True(readBack.IsValid, readBack.Error);
        var revalidated = XmlValidator.Validate(readBack.DataJson, schema);
        Assert.True(revalidated.IsBuilt, revalidated.Error);
        Assert.Empty(revalidated.Issues);

        // 5. Универсальный контур правил ловит конфликт обеих веток Owner (xs:choice) и дубликаты FileName,
        // а контур полей ловит невалидный email и SourceRatio > 100.
        const string invalidData = """
            {
              "construction": {
                "DeepContainer": {
                  "VeryLongIntermediateSegmentNameForTestingTruncation": {
                    "TechnicalEconomicIndicatorsSegmentName": {
                      "Email": "not-an-email",
                      "Num": 0,
                      "SourceRatio": 150
                    }
                  }
                },
                "Owner": {
                  "Organization": { "FullName": "ООО Строй" },
                  "ForeignOrganization": { "OrgFullName": "Foreign LLC" }
                },
                "ProjectDocument": [
                  { "File": { "FileName": "dup.pdf" } },
                  { "File": { "FileName": "dup.pdf" } }
                ]
              }
            }
            """;

        var fieldIssues = DocumentCheckRules.Inspect(invalidData, schema, only: null, activeObjectKind: null, compiled: compiled);
        Assert.Contains(fieldIssues, i => i.Code == DocumentIssueCodes.FormatInvalid && i.XmlPath!.EndsWith("/Email", StringComparison.Ordinal));
        Assert.Contains(fieldIssues, i => i.Code == DocumentIssueCodes.ValueOutOfRange && i.XmlPath!.EndsWith("/Num", StringComparison.Ordinal));
        Assert.Contains(fieldIssues, i => i.Code == DocumentIssueCodes.ValueOutOfRange && i.XmlPath!.EndsWith("/SourceRatio", StringComparison.Ordinal));

        var ctx = DocumentContext.Create(null, invalidData, schema, compiled);
        var ruleIssues = DocumentRuleSet.Inspect(ctx, schema, (IReadOnlyDictionary<string, IReadOnlySet<string>>?)null, compiled).ToArray();
        Assert.Contains(ruleIssues, i => i.Code == DocumentIssueCodes.MutuallyExclusive);
        Assert.Contains(ruleIssues, i => i.Code == DocumentIssueCodes.CrossField && i.Message.Contains("dup.pdf"));
    }

    // [fix(form-validation)] Проверяем, что длинная подпись ветки xs:choice обрезается по границе слова, а не посередине слова.
    [Fact]
    public void Choice_branch_label_truncates_on_word_boundary()
    {
        const string xsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="Root">
                <xs:complexType>
                  <xs:choice>
                    <xs:sequence>
                      <xs:element name="A" type="xs:string">
                        <xs:annotation>
                          <xs:documentation>Категория пожарной и взрывопожарной опасности</xs:documentation>
                        </xs:annotation>
                      </xs:element>
                      <xs:element name="B" type="xs:string" />
                      <xs:element name="C" type="xs:string" />
                    </xs:sequence>
                    <xs:element name="Parts" type="xs:string">
                      <xs:annotation>
                        <xs:documentation>Очень длинное описание второй ветки выбора которое явно превышает лимит символов для подписи</xs:documentation>
                      </xs:annotation>
                    </xs:element>
                  </xs:choice>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var bytes = Encoding.UTF8.GetBytes(xsd);
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.98", "Word boundary", TestHelpers.Now, TestHelpers.Now);
        schema.ReplacePackage(
            [new Memorandum.Domain.Schemas.SchemaPackageFile(SchemaFileKind.Xsd, "test.xsd", "application/xml", bytes, TestHelpers.Now)],
            TestHelpers.Now);
        var compiled = CompiledSchema.Compile(schema)!;

        var group = Assert.Single(compiled.ChoiceSpecs);
        Assert.Equal("Категория пожарной и взрывопожарной опасности (+2)", group.Branches[0].Label);
        Assert.EndsWith("…", group.Branches[1].Label);
        Assert.DoesNotContain("символо…", group.Branches[1].Label);
    }

    // [fix(versions-schema-xsd)] Проверяем, что неполный составной блок DesignerNote (только @Title без SubTitle/Text/Table)
    // возвращает понятную русскую ошибку и корректный раздел/XmlPath как в fields-контуре, так и в XSD-валидаторе.
    [Fact]
    public void DesignerNote_incomplete_content_reports_informative_russian_error_and_section()
    {
        const string xsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:complexType name="tTextBlockTable">
                <xs:sequence>
                  <xs:choice maxOccurs="unbounded">
                    <xs:element name="SubTitle" type="xs:string" maxOccurs="unbounded">
                      <xs:annotation><xs:documentation>Подзаголовок</xs:documentation></xs:annotation>
                    </xs:element>
                    <xs:element name="Text" type="xs:string" maxOccurs="unbounded">
                      <xs:annotation><xs:documentation>Произвольное текстовое описание</xs:documentation></xs:annotation>
                    </xs:element>
                    <xs:element name="Table" type="xs:string" maxOccurs="unbounded">
                      <xs:annotation><xs:documentation>Произвольная таблица</xs:documentation></xs:annotation>
                    </xs:element>
                  </xs:choice>
                </xs:sequence>
                <xs:attribute name="Title" type="xs:string" use="optional" />
              </xs:complexType>
              <xs:element name="Construction">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="DesignerNote" type="tTextBlockTable" minOccurs="0" maxOccurs="unbounded" />
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var bytes = Encoding.UTF8.GetBytes(xsd);
        var archive = SchemaPackage.Read(bytes, "note.xsd", null);
        Assert.True(archive.IsValid, archive.CompileError);
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.97", "DesignerNote test", TestHelpers.Now, TestHelpers.Now);
        schema.ReplacePackage(
            [new Memorandum.Domain.Schemas.SchemaPackageFile(SchemaFileKind.Xsd, "note.xsd", "application/xml", bytes, TestHelpers.Now)],
            TestHelpers.Now);
        schema.MarkCompiled(archive.EntryPoint, archive.TargetNamespace, archive.Fields, TestHelpers.Now, sections: archive.Sections);
        var compiled = CompiledSchema.Compile(schema)!;

        // Только атрибут @Title без SubTitle/Text/Table
        const string badData = """
            {
              "construction": {
                "DesignerNote": [{ "@Title": "Пояснения" }]
              }
            }
            """;

        var fieldIssues = DocumentCheckRules.Inspect(badData, schema, only: null, activeObjectKind: null, compiled: compiled);
        var fieldIssue = Assert.Single(fieldIssues, i => i.IsError);
        Assert.Equal("construction", fieldIssue.SectionCode);
        Assert.Equal("/Construction/DesignerNote", fieldIssue.XmlPath);
        Assert.Contains("Подзаголовок", fieldIssue.Message);

        var xsdResult = XmlValidator.Validate(badData, schema);
        var xsdIssue = Assert.Single(xsdResult.Issues);
        Assert.Equal(DocumentIssueCodes.XsdIncomplete, xsdIssue.Code);
        Assert.Equal("construction", xsdIssue.SectionCode);
        Assert.Equal("/Construction/DesignerNote", xsdIssue.XmlPath);
        Assert.Contains("Примечание разработчика", xsdIssue.Message);
        Assert.Contains("SubTitle", xsdIssue.Message);
        Assert.DoesNotContain("Документ: значение не соответствует типу данных", xsdIssue.Message);
    }

    [Fact]
    public void Invalid_child_element_resolves_parent_container_and_expected_field_label()
    {
        const string xsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
              <xs:element name="Construction">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="NonIndustrialObject">
                      <xs:complexType>
                        <xs:sequence>
                          <xs:element name="Name" type="xs:string">
                            <xs:annotation><xs:documentation>Наименование объекта капитального строительства</xs:documentation></xs:annotation>
                          </xs:element>
                          <xs:element name="MainTEI" minOccurs="0" maxOccurs="unbounded">
                            <xs:complexType>
                              <xs:sequence>
                                <xs:element name="Name" type="xs:string">
                                  <xs:annotation><xs:documentation>Наименование показателя</xs:documentation></xs:annotation>
                                </xs:element>
                              </xs:sequence>
                            </xs:complexType>
                          </xs:element>
                        </xs:sequence>
                      </xs:complexType>
                    </xs:element>
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var bytes = Encoding.UTF8.GetBytes(xsd);
        var archive = SchemaPackage.Read(bytes, "note.xsd", null);
        Assert.True(archive.IsValid, archive.CompileError);
        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.98", "Invalid child test", TestHelpers.Now, TestHelpers.Now);
        schema.ReplacePackage(
            [new Memorandum.Domain.Schemas.SchemaPackageFile(SchemaFileKind.Xsd, "note.xsd", "application/xml", bytes, TestHelpers.Now)],
            TestHelpers.Now);
        schema.MarkCompiled(archive.EntryPoint, archive.TargetNamespace, archive.Fields, TestHelpers.Now, sections: archive.Sections);

        // Заполнен только MainTEI без обязательного NonIndustrialObject/Name
        const string data = """
            {
              "construction": {
                "NonIndustrialObject": {
                  "MainTEI": [{ "Name": "Общая площадь" }]
                }
              }
            }
            """;

        var xsdResult = XmlValidator.Validate(data, schema);
        var issue = Assert.Single(xsdResult.Issues);
        Assert.Equal(DocumentIssueCodes.XsdUnexpected, issue.Code);
        Assert.Contains("Непроизводственный объект", issue.Message);
        Assert.Contains("Наименование объекта капитального строительства", issue.Message);
        Assert.Equal("/Construction/NonIndustrialObject/Name", issue.XmlPath);
        Assert.NotNull(issue.Field);
    }

    // [fix(audit-2026-12-26-v2)] Регрессионные тесты аудита: защита от рекурсивного XSD, цепочки simpleType,
    // точная классификация XSD-ошибок, кириллический корень + dd.MM.yyyy и откреплённые подписи .sig/.p7s.
    [Fact]
    public void Recursive_xsd_type_terminates_cleanly_without_exhausting_memory()
    {
        const string xsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
              <xs:complexType name="tNode">
                <xs:sequence>
                  <xs:element name="Title" type="xs:string" />
                  <xs:element name="Child" type="tNode" minOccurs="0" maxOccurs="unbounded" />
                </xs:sequence>
              </xs:complexType>
              <xs:element name="Root" type="tNode" />
            </xs:schema>
            """;

        var bytes = Encoding.UTF8.GetBytes(xsd);
        var archive = SchemaPackage.Read(bytes, "recursive.xsd", null);
        Assert.True(archive.IsValid, archive.CompileError);
        Assert.NotEmpty(archive.Fields);
        Assert.True(archive.Fields.Count < 100);
    }

    [Fact]
    public void Derived_decimal_and_order_date_element_are_classified_accurately()
    {
        const string xsd = """
            <?xml version="1.0" encoding="utf-8"?>
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
              <xs:simpleType name="tAmount">
                <xs:restriction base="xs:decimal">
                  <xs:fractionDigits value="2" />
                </xs:restriction>
              </xs:simpleType>
              <xs:simpleType name="tPositiveAmount">
                <xs:restriction base="tAmount">
                  <xs:minExclusive value="0" />
                </xs:restriction>
              </xs:simpleType>
              <xs:element name="Doc">
                <xs:complexType>
                  <xs:sequence>
                    <xs:element name="Cost" type="tPositiveAmount" />
                    <xs:element name="OrderDate" type="xs:date" />
                  </xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;

        var bytes = Encoding.UTF8.GetBytes(xsd);
        var archive = SchemaPackage.Read(bytes, "derived.xsd", null);
        Assert.True(archive.IsValid, archive.CompileError);

        var costField = Assert.Single(archive.Fields, f => f.XmlPath == "/Doc/Cost");
        Assert.Equal(FieldKind.Number, costField.Kind);

        var schema = SchemaVersion.Register(DocumentKinds.Default, null, "01.99", "Derived test", TestHelpers.Now, TestHelpers.Now);
        schema.ReplacePackage(
            [new Memorandum.Domain.Schemas.SchemaPackageFile(SchemaFileKind.Xsd, "derived.xsd", "application/xml", bytes, TestHelpers.Now)],
            TestHelpers.Now);
        schema.MarkCompiled(archive.EntryPoint, archive.TargetNamespace, archive.Fields, TestHelpers.Now, sections: archive.Sections);

        // Валидные число с пробелом-разделителем тысяч (NBSP) и русская дата dd.MM.yyyy должны пройти XSD
        const string validData = """{"doc":{"Cost":"1\u00A0250,50","OrderDate":"26.12.2026"}}""";
        var okResult = XmlValidator.Validate(validData, schema);
        Assert.True(okResult.IsBuilt && okResult.Issues.Count == 0, string.Join("; ", okResult.Issues.Select(i => i.Message)));

        // Ошибка типа в элементе OrderDate не должна ошибочно получить код XsdOrder
        const string badDateData = """{"doc":{"Cost":"100","OrderDate":"not-a-date"}}""";
        var badResult = XmlValidator.Validate(badDateData, schema);
        var issue = Assert.Single(badResult.Issues);
        Assert.NotEqual(DocumentIssueCodes.XsdOrder, issue.Code);
        Assert.Equal(DocumentIssueCodes.XsdType, issue.Code);
    }

    [Fact]
    public void Detached_electronic_signature_extensions_are_accepted()
    {
        Assert.True(DocumentAttachment.IsAllowedType("sign.pdf.sig", "application/octet-stream"));
        Assert.True(DocumentAttachment.IsAllowedType("sign.pdf.sgn", "application/pkcs7-signature"));
        Assert.True(DocumentAttachment.IsAllowedType("sign.pdf.p7s", "application/pkcs7-signature"));
        Assert.False(DocumentAttachment.IsAllowedType("evil.exe", "application/octet-stream"));
    }
}
