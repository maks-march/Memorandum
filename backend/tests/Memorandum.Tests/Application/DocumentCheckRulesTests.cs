using Memorandum.Application.Documents;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Tests.Application;

/// <summary>
/// Правила проверки документа: обязательные поля, формат, тип значения и пустой каталог.
/// </summary>
public sealed class DocumentCheckRulesTests
{
    private const long SchemaVersionId = 30;

    private static SchemaVersion Schema(params SchemaField[] fields)
    {
        var schema = SchemaVersion
            .Register(DocumentKinds.Default, null, "01.07", "Редакция 01.07", TestHelpers.Now, TestHelpers.Now)
            .WithId(SchemaVersionId);

        schema.Publish(
            new string('a', 64),
            [new SchemaFile(SchemaFileKind.Xsd, "01.07.xsd", "01.07.xsd", 100, new string('b', 64), null)],
            fields,
            TestHelpers.Now);

        return schema;
    }

    private static SchemaField Required(string fieldId, string section, FieldKind kind) =>
        new(fieldId, section, "Площадь", kind, required: true, sortOrder: 1);

    private static SchemaField Optional(string fieldId, string section, FieldKind kind, string? format = null) =>
        new(fieldId, section, "Показатель", kind, required: false, sortOrder: 2, format: format);

    private static IReadOnlyCollection<DocumentCheckIssue> Inspect(string? dataJson, SchemaVersion? schema) =>
        DocumentCheckRules.Inspect(dataJson, schema);

    [Fact]
    public void Empty_required_field_is_error_with_field_path()
    {
        var schema = Schema(Required("tep.area", "tep", FieldKind.Number));

        var issue = Assert.Single(Inspect("""{"tep":{}}""", schema).Where(item => item.IsError).ToArray());

        Assert.True(issue.IsError);
        Assert.Equal("required_missing", issue.Code);
        Assert.Equal("tep.area", issue.Field);
        Assert.Equal(DocumentSectionCode.Tep, issue.Section);
    }

    [Fact]
    public void Filled_required_field_passes_and_short_name_is_accepted()
    {
        var schema = Schema(Required("tep.area", "tep", FieldKind.Number));

        var issues = Inspect("""{"tep":{"area":"1200,5"}}""", schema);

        // Ошибок нет: остаются только предупреждения про разделы без каталога.
        Assert.DoesNotContain(issues, issue => issue.IsError);
        Assert.All(issues, issue => Assert.Equal("PARTIAL_CHECK", issue.Code));
        Assert.Equal(9, issues.Count);
    }

    [Fact]
    public void Wrong_number_is_error_even_without_format()
    {
        var schema = Schema(Required("tep.area", "tep", FieldKind.Number));

        var issues = Inspect("""{"tep":{"area":"много"}}""", schema).Where(issue => issue.IsError).ToArray();

        var issue = Assert.Single(issues);

        Assert.Equal("kind_invalid", issue.Code);
        Assert.Equal("tep.area", issue.Field);
    }

    [Fact]
    public void Value_by_wrong_format_is_error()
    {
        var schema = Schema(Optional("participants.inn", "participants", FieldKind.String, format: "inn"));

        var issues = Inspect("""{"participants":{"inn":"12345"}}""", schema)
            .Where(item => item.IsError)
            .ToArray();

        var issue = Assert.Single(issues);

        Assert.Equal("format_invalid", issue.Code);
        Assert.Equal("participants.inn", issue.Field);
    }

    [Fact]
    public void Unknown_format_does_not_block_check()
    {
        var schema = Schema(Optional("tep.code", "tep", FieldKind.String, format: "unified-code"));

        var issues = Inspect("""{"tep":{"code":"42-х"}}""", schema);

        Assert.DoesNotContain(issues, issue => issue.IsError);
    }

    [Fact]
    public void Section_without_catalog_gives_warning_not_error()
    {
        var schema = Schema(Required("tep.area", "tep", FieldKind.Number));

        var issues = Inspect("""{"tep":{"area":"1200"}}""", schema);

        Assert.All(issues, issue => Assert.Equal("PARTIAL_CHECK", issue.Code));
        Assert.Equal(9, issues.Count);
    }

    [Fact]
    public void Manifest_rules_read_values_from_dynamic_sections()
    {
        var field = new SchemaField("Root.Value", "customsection", "Значение", FieldKind.String,
            required: false, sortOrder: 1,
            rules: "[{\"when\":\"customsection.Value == 'yes'\",\"required\":true,\"message\":\"Нужно\"}]");
        var schema = Schema(field);
        var context = DocumentContext.Create(null, """{"customsection":{"Root":{"Value":"yes"}}}""", schema);
        Assert.True(DocumentRuleSet.Matches("customsection.Value == 'yes'", context));
        Assert.True(context.HasValue(field));
        Assert.DoesNotContain(DocumentRuleSet.Inspect(context, schema, null), issue =>
            issue.Code == DocumentIssueCodes.ConditionalRequired);
    }

    [Fact]
    public void Document_without_schema_gets_single_warning()
    {
        var issues = Inspect("{}", schema: null);

        // Десять разделов без каталога и одно общее предупреждение по документу.
        Assert.Equal(11, issues.Count);
        Assert.All(issues, issue => Assert.False(issue.IsError));
        Assert.All(issues, issue => Assert.Equal("PARTIAL_CHECK", issue.Code));
        Assert.Contains(issues, issue => issue.Section is null);
    }

    [Fact]
    public void Broken_json_does_not_throw_and_reports_required_field()
    {
        var schema = Schema(Required("tep.area", "tep", FieldKind.Number));

        var issues = Inspect("{", schema).Where(issue => issue.IsError).ToArray();

        Assert.Equal("required_missing", Assert.Single(issues).Code);
    }

    [Fact]
    public void Date_boolean_and_number_are_checked_by_kind()
    {
        var schema = Schema(
            new SchemaField("basis.date", "basis", "Дата", FieldKind.Date, required: false, sortOrder: 1),
            new SchemaField("extra.flag", "extra", "Признак", FieldKind.Boolean, required: false, sortOrder: 2),
            Optional("tep.area", "tep", FieldKind.Number));

        var issues = Inspect(
            """{"basis":{"date":"05.03.2026"},"extra":{"flag":"да"},"tep":{"area":"1 200"}}""",
            schema);

        Assert.DoesNotContain(issues, issue => issue.IsError);
    }

    [Fact]
    public void Check_dto_carries_issue_counts_and_schema_code()
    {
        var schema = Schema(Required("tep.area", "tep", FieldKind.Number));
        var document = Document.Create(
            Project(),
            Organization(),
            schema,
            "Записка",
            TestHelpers.Now);

        var check = document.RecordCheck(
            ok: false,
            Inspect("{}", schema),
            TestHelpers.Now,
            "editor");

        var dto = DocumentCheckRules.ToDto(check, schema.Code, dataVersion: 1);

        Assert.False(dto.Ok);
        Assert.Equal("01.07", dto.SchemaCode);
        Assert.Equal(1, dto.ErrorCount);
        Assert.Equal(9, dto.WarningCount);
        var required = Assert.Single(dto.Errors.Where(issue => issue.Code == "required_missing").ToArray());

        Assert.Equal("tep.area", required.FieldId);
        Assert.Equal("tep", required.Section);
        Assert.Null(required.XmlPath);
    }

    private static Memorandum.Domain.Organizations.Organization Organization() =>
        Memorandum.Domain.Organizations.Organization
            .Create("ООО «Проект»", TestHelpers.Now)
            .WithId(10);

    private static Memorandum.Domain.Projects.Project Project() =>
        Memorandum.Domain.Projects.Project
            .Create(
                Organization(),
                "Жилой комплекс",
                "Дом № 1",
                Memorandum.Domain.Projects.WorkType.Construction,
                Memorandum.Domain.Projects.ObjectKind.NonIndustrial,
                TestHelpers.Now)
            .WithId(20);
}
