using Memorandum.Application.Common;

namespace Memorandum.Application.Schemas;

/// <summary>Итог пересборки комплекта: годен ли он и что сказала компиляция.</summary>
/// <param name="Ok">Набор схем собрался и каталог полей прочитан.</param>
/// <param name="CompileMessage">Сообщение компиляции: ошибка набора или отметка об успехе.</param>
/// <param name="CompiledAt">Когда комплект собран.</param>
/// <param name="SerializerVersion">Версия правил сериализации XML, по которым работает сервис.</param>
public sealed record SchemaCompileDto(bool Ok, string? CompileMessage, DateTime? CompiledAt, int SerializerVersion);

/// <summary>Файл комплекта с содержимым: нужен скачиванию XSD и XSL из админки.</summary>
/// <param name="Kind">Xsd, Xsl или Other.</param>
/// <param name="Path">Путь внутри комплекта.</param>
/// <param name="ContentType">Тип содержимого для ответа.</param>
/// <param name="Sha256">Хеш файла: значение <c>ETag</c> скачивания.</param>
/// <param name="Content">Байты файла.</param>
public sealed record SchemaPackageContentDto(
    string Kind,
    string Path,
    string ContentType,
    string Sha256,
    byte[] Content);

/// <summary>Изменение поля между версиями схемы.</summary>
/// <param name="FieldId">Поле каталога.</param>
/// <param name="State">added, removed или changed.</param>
/// <param name="From">Значение в исходной версии; <c>null</c> — поля не было.</param>
/// <param name="To">Значение в сравниваемой версии; <c>null</c> — поля больше нет.</param>
public sealed record SchemaManifestDiffDto(string FieldId, string State, string? From, string? To);

/// <summary>
/// Админка схем: пересборка, каталог, файлы комплекта, дифф манифестов и выгрузка манифеста.
/// </summary>
/// <remarks>
/// Всё под сервисным администратором: версия схемы общая для всех организаций,
/// а её комплект определяет проверку и выгрузку документов.
/// </remarks>
public interface ISchemaAdminService
{
    /// <summary>
    /// Пересборка набора схем по загруженному комплекту. Успех отмечается в версии,
    /// неудача — <c>SCHEMA_COMPILE_FAILED</c> с текстом ошибки, версия при этом не портится.
    /// </summary>
    /// <summary>Пересборка набора; вид уточняет версию, если код есть у нескольких видов.</summary>
    Task<Result<SchemaCompileDto>> CompileAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default);

    Task<Result<SchemaCatalogDto>> GetCatalogAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>Файл комплекта по пути внутри архива; неизвестный путь — 404.</summary>
    Task<Result<SchemaPackageContentDto>> GetFileAsync(
        string code,
        string path,
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>Что изменилось между манифестами двух версий: поля и объявления.</summary>
    Task<Result<IReadOnlyList<SchemaManifestDiffDto>>> GetManifestDiffAsync(
        string code,
        string from,
        string? kind = null,
        CancellationToken cancellationToken = default);

    /// <summary>Манифест версии в формате загрузки: выгружается для миграции и аудита.</summary>
    Task<Result<SchemaManifestDto>> GetManifestAsync(
        string code,
        string? kind = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Манифест версии схемы в формате загрузки (§13.1).</summary>
/// <param name="SchemaCode">Код версии.</param>
/// <param name="Version">Номер правки манифеста: растёт с каждой публикацией комплекта.</param>
/// <param name="GeneratedAt">Когда опубликован комплект.</param>
/// <param name="Fields">Поля каталога в порядке вывода — тот же каталог, что строит форму.</param>
public sealed record SchemaManifestDto(
    string SchemaCode,
    int Version,
    DateTime? GeneratedAt,
    IReadOnlyList<SchemaFieldDto> Fields);
