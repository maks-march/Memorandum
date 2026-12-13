using Memorandum.Application.Schemas;

namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Манифест формы: версия схемы и её каталог полей.</summary>
/// <param name="SchemaCode">Код версии схемы.</param>
/// <param name="SchemaTitle">Название редакции.</param>
/// <param name="Version">Версия комплекта: хеш файлов схемы.</param>
/// <param name="Fields">Поля в порядке вывода: раздел, затем порядок в разделе.</param>
public sealed record FormManifestHttpResponse(
    string SchemaCode,
    string SchemaTitle,
    string? Version,
    IReadOnlyList<SchemaFieldHttpResponse> Fields)
{
    public static FormManifestHttpResponse From(FormManifestDto dto) =>
        new(
            dto.SchemaCode,
            dto.SchemaTitle,
            dto.Version,
            dto.Fields.Select(SchemaFieldHttpResponse.From).ToArray());

    /// <summary>Моковый манифест для <c>/api/v1/mocks/schema-versions/{code}/form-manifest</c>.</summary>
    public static FormManifestHttpResponse Mock(string code = "01.07") =>
        new(code, $"Редакция {code}", new string('a', 64), SchemaFieldHttpResponse.MockList());
}
