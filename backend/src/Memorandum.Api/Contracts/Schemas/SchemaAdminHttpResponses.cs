namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Итог пересборки комплекта схемы.</summary>
/// <param name="Ok">Комплект собран, каталог полей прочитан.</param>
/// <param name="CompileMessage">Ошибка компиляции; <c>null</c> — ошибок нет.</param>
/// <param name="CompiledAt">Когда комплект собран.</param>
/// <param name="SerializerVersion">Версия правил сериализации XML в сервисе.</param>
public sealed record SchemaCompileHttpResponse(
    bool Ok,
    string? CompileMessage,
    DateTime? CompiledAt,
    int SerializerVersion)
{
    public static SchemaCompileHttpResponse From(Memorandum.Application.Schemas.SchemaCompileDto dto) =>
        new(dto.Ok, dto.CompileMessage, dto.CompiledAt, dto.SerializerVersion);
}

/// <summary>Каталог комплекта: что объявляет схема и что из этого ушло в словари.</summary>
public sealed record SchemaCatalogHttpResponse(
    IReadOnlyList<string> ComplexTypes,
    IReadOnlyList<string> SimpleTypes,
    int Keys,
    IReadOnlyList<SchemaCatalogDictionaryHttpResponse> Dictionaries,
    IReadOnlyList<string> Elements)
{
    public static SchemaCatalogHttpResponse From(Memorandum.Application.Schemas.SchemaCatalogDto dto) =>
        new(
            dto.ComplexTypes,
            dto.SimpleTypes,
            dto.Keys,
            dto.Dictionaries.Select(SchemaCatalogDictionaryHttpResponse.From).ToArray(),
            dto.Elements);
}

/// <summary>Словарь версии в каталоге админки.</summary>
public sealed record SchemaCatalogDictionaryHttpResponse(string Code, string Name, int Values)
{
    public static SchemaCatalogDictionaryHttpResponse From(
        Memorandum.Application.Schemas.SchemaCatalogDictionaryDto dto) =>
        new(dto.Code, dto.Name, dto.Values);
}

/// <summary>Изменение поля между версиями схемы.</summary>
/// <param name="FieldId">Поле каталога.</param>
/// <param name="State">added, removed или changed.</param>
/// <param name="From">Описание поля в исходной версии.</param>
/// <param name="To">Описание поля в сравниваемой версии.</param>
public sealed record SchemaManifestDiffHttpResponse(string FieldId, string State, string? From, string? To)
{
    public static SchemaManifestDiffHttpResponse Of(
        Memorandum.Application.Schemas.SchemaManifestDiffDto dto) =>
        new(dto.FieldId, dto.State, dto.From, dto.To);
}
