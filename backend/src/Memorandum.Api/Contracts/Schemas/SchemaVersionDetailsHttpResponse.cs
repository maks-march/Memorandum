using Memorandum.Application.Schemas;

namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Версия схемы с состоянием комплекта: ответ на загрузку архива.</summary>
/// <param name="Code">Код версии.</param>
/// <param name="Title">Название редакции.</param>
/// <param name="Kind">Вид документа: код для запросов.</param>
/// <param name="KindTitle">Название вида для списков и карточки.</param>
/// <param name="EffectiveFrom">С какой даты действует.</param>
/// <param name="PublishedAt">Когда комплект опубликован; <c>null</c> — не опубликован.</param>
/// <param name="IsActive">Доступна для новых документов.</param>
/// <param name="IsDefault">Версия по умолчанию.</param>
/// <param name="Sha256">Хеш комплекта.</param>
/// <param name="EntryPoint">Корневой XSD.</param>
/// <param name="TargetNamespace">Целевое пространство имён.</param>
/// <param name="CompileMessage">Ошибка компиляции; <c>null</c> — комплект собрался.</param>
/// <param name="CompiledAt">Когда компилировали.</param>
/// <param name="Files">Файлы комплекта.</param>
/// <param name="FieldCount">Сколько полей в каталоге версии.</param>
/// <param name="RegistryCode">Код версии в реестре Минстроя (П9.5).</param>
/// <param name="EffectiveTo">Последняя дата действия редакции.</param>
/// <param name="IsPublic">Версия видна организациям.</param>
public sealed record SchemaVersionDetailsHttpResponse(
    string Code,
    string Title,
    string Kind,
    string KindTitle,
    DateTime EffectiveFrom,
    DateTime? PublishedAt,
    bool IsActive,
    bool IsDefault,
    string? Sha256,
    string? EntryPoint,
    string? TargetNamespace,
    string? CompileMessage,
    DateTime? CompiledAt,
    IReadOnlyList<SchemaPackageFileHttpResponse> Files,
    int FieldCount,
    string? RegistryCode = null,
    DateTime? EffectiveTo = null,
    bool IsPublic = true)
{
    public static SchemaVersionDetailsHttpResponse From(SchemaVersionDetailsDto dto) =>
        new(
            dto.Code,
            dto.Title,
            dto.Kind,
            dto.KindTitle,
            dto.EffectiveFrom,
            dto.PublishedAt,
            dto.IsActive,
            dto.IsDefault,
            dto.Sha256,
            dto.EntryPoint,
            dto.TargetNamespace,
            dto.CompileMessage,
            dto.CompiledAt,
            dto.Files.Select(SchemaPackageFileHttpResponse.From).ToArray(),
            dto.FieldCount,
            dto.RegistryCode,
            dto.EffectiveTo,
            dto.IsPublic);
}

/// <summary>Файл комплекта схемы.</summary>
/// <param name="Kind">Xsd, Xsl или Other.</param>
/// <param name="Path">Путь внутри комплекта.</param>
/// <param name="SizeBytes">Размер файла.</param>
/// <param name="Sha256">Хеш файла.</param>
public sealed record SchemaPackageFileHttpResponse(string Kind, string Path, long SizeBytes, string Sha256)
{
    public static SchemaPackageFileHttpResponse From(SchemaPackageFileDto dto) =>
        new(dto.Kind, dto.Path, dto.SizeBytes, dto.Sha256);
}
