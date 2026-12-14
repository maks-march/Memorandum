namespace Memorandum.Infrastructure.Seeding;

/// <summary>Содержимое файла сидов: организация, пользователи, схемы, проекты.</summary>
/// <remarks>
/// Все поля необязательные на уровне типов: файл правится руками, и ошибку
/// в нём должен объяснить загрузчик, а не разбор JSON.
/// </remarks>
public sealed record SeedData(
    SeedOrganization? Organization,
    IReadOnlyList<SeedUser> Users,
    IReadOnlyList<SeedSchemaVersion> SchemaVersions,
    IReadOnlyList<SeedProject> Projects,
    IReadOnlyList<SeedDictionaryItem>? Dictionaries = null);

/// <summary>Организация, в которую попадают пользователи и проекты из файла.</summary>
public sealed record SeedOrganization(
    string? Name,
    string? Inn,
    string? Kpp,
    string? Ogrn,
    string? Address);

/// <summary>Учётная запись: пароль хранится только в файле и сразу хешируется.</summary>
public sealed record SeedUser(
    string? Email,
    string? Password,
    string? FullName,
    string? Position,
    string? Role,
    bool IsServiceAdmin);

/// <summary>Версия XML-схемы; <c>IsDefault</c> — та, что подписана «актуальная».</summary>
public sealed record SeedSchemaVersion(
    string? Code,
    string? Title,
    DateTime EffectiveFrom,
    bool IsDefault,
    bool IsActive,
    /// <summary>Вид документа; в сиде не указан — пояснительная записка.</summary>
    string? Kind = null,
    /// <summary>Название вида: у встроенных видов берётся из домена, у загруженных — из сида.</summary>
    string? KindTitle = null);

/// <summary>Проект организации и документы в нём.</summary>
public sealed record SeedProject(
    string? Name,
    string? ObjectName,
    string? WorkType,
    string? ObjectKind,
    string? AddressText,
    string? Code,
    IReadOnlyList<SeedDocument> Documents);

/// <summary>
/// Документ проекта; статус задаётся результатом проверки, как в домене.
/// Содержимое разделов заполняется до проверки: иначе «проверенный» документ
/// не прошёл бы собственную проверку.
/// </summary>
public sealed record SeedDocument(
    string? Title,
    string? SchemaCode,
    string? Status,
    string? Data = null);

/// <summary>
/// Элемент справочника: общие справочники сервиса и значения, которые схема
/// приносит с собой (привязка к версии обязательна для <c>xsd</c>-словарей).
/// </summary>
public sealed record SeedDictionaryItem(
    string? Kind,
    string? Code,
    string? Name,
    string? ParentCode = null,
    string? Version = null,
    int SortOrder = 0,
    string? ReferenceCode = null);
