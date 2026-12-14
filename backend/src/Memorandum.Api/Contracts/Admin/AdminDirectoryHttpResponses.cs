using Memorandum.Application.Administration;

namespace Memorandum.Api.Contracts.Admin;

/// <summary>Версия схемы в админском перечне: строка таблицы «Версии схем».</summary>
/// <param name="Code">Код версии.</param>
/// <param name="Title">Название редакции.</param>
/// <param name="Kind">Вид документа: код для запросов.</param>
/// <param name="KindTitle">Название вида для подписи.</param>
/// <param name="EffectiveFrom">С какой даты действует.</param>
/// <param name="EffectiveTo">Последняя дата действия; <c>null</c> — бессрочно.</param>
/// <param name="PublishedAt">Когда опубликован комплект.</param>
/// <param name="UploadedByName">Кто загрузил комплект.</param>
/// <param name="IsActive">Версия доступна для новых документов.</param>
/// <param name="IsPublic">Версия видна организациям.</param>
/// <param name="RegistryCode">Код в реестре Минстроя.</param>
/// <param name="IsRunnable">Комплект собран и каталог полей прочитан.</param>
/// <param name="CompileMessage">Ошибка последней сборки.</param>
/// <param name="DocumentsCount">Сколько документов заполняется по версии.</param>
public sealed record AdminSchemaVersionHttpResponse(
    string Code,
    string Title,
    string Kind,
    string KindTitle,
    DateTime EffectiveFrom,
    DateTime? EffectiveTo,
    DateTime? PublishedAt,
    string? UploadedByName,
    bool IsActive,
    bool IsPublic,
    string? RegistryCode,
    bool IsRunnable,
    string? CompileMessage,
    int DocumentsCount)
{
    public static AdminSchemaVersionHttpResponse From(AdminSchemaVersionDto dto) =>
        new(
            dto.Code,
            dto.Title,
            dto.Kind,
            dto.KindTitle,
            dto.EffectiveFrom,
            dto.EffectiveTo,
            dto.PublishedAt,
            dto.UploadedByName,
            dto.IsActive,
            dto.IsPublic,
            dto.RegistryCode,
            dto.IsRunnable,
            dto.CompileMessage,
            dto.DocumentsCount);
}

/// <summary>Организация в админском перечне: реквизиты и счётчики строки.</summary>
public sealed record AdminOrganizationHttpResponse(
    long Id,
    string Name,
    string? AdminName,
    bool IsActive,
    int MembersCount,
    int ProjectsCount,
    int DocumentsCount)
{
    public static AdminOrganizationHttpResponse From(AdminOrganizationDto dto) =>
        new(
            dto.Id,
            dto.Name,
            dto.AdminName,
            dto.IsActive,
            dto.MembersCount,
            dto.ProjectsCount,
            dto.DocumentsCount);
}

/// <summary>Страница админского перечня документов.</summary>
public sealed record AdminDocumentPageHttpResponse(
    IReadOnlyList<AdminDocumentHttpResponse> Items,
    int Total,
    int Page,
    int PageSize)
{
    public static AdminDocumentPageHttpResponse From(AdminDocumentPageDto dto) =>
        new(
            dto.Items.Select(AdminDocumentHttpResponse.From).ToArray(),
            dto.Total,
            dto.Page,
            dto.PageSize);
}

/// <summary>Раздел версии схемы: код, подпись и порядок вывода формы.</summary>
/// <param name="Code">Код раздела в содержимом документа и в маршрутах.</param>
/// <param name="Title">Название раздела для заголовка формы.</param>
/// <param name="Order">Порядок раздела в документе.</param>
public sealed record SchemaSectionHttpResponse(string Code, string Title, int Order)
{
    public static SchemaSectionHttpResponse From(Memorandum.Application.Schemas.SchemaSectionDto dto) =>
        new(dto.Code, dto.Title, dto.Order);
}

/// <summary>Документ в админском перечне: та же строка, что в списке документов.</summary>
public sealed record AdminDocumentHttpResponse(
    long Id,
    long ProjectId,
    string ProjectName,
    string Title,
    string OrganizationName,
    string? Author,
    string Status,
    string SchemaCode,
    string Kind,
    string KindTitle,
    DateTime UpdatedAt)
{
    public static AdminDocumentHttpResponse From(AdminDocumentDto dto) =>
        new(
            dto.Id,
            dto.ProjectId,
            dto.ProjectName,
            dto.Title,
            dto.OrganizationName,
            dto.Author,
            dto.Status,
            dto.SchemaCode,
            dto.Kind,
            dto.KindTitle,
            dto.UpdatedAt);
}
