using Memorandum.Application.Common;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Documents;

/// <summary>
/// Редактор пояснительной записки: карточка, правка, разделы, участники, версии.
/// </summary>
/// <remarks>
/// Отдельно от <see cref="IDocumentService"/>: чтение списка и создание документа
/// нужны на других экранах, а здесь — работа с содержимым одного документа.
/// </remarks>
public interface IDocumentEditorService
{
    /// <summary>Карточка документа: метаданные, снимок объекта, разделы, прогресс.</summary>
    Task<Result<DocumentDetailsDto>> GetAsync(
        long documentId,
        CancellationToken cancellationToken = default);

    /// <summary>Заголовок и ответственный: то, что меняется без открытия редактора.</summary>
    Task<Result<DocumentDetailsDto>> UpdateAsync(
        long documentId,
        UpdateDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentSectionDto>>> GetSectionsAsync(
        long documentId,
        CancellationToken cancellationToken = default);

    /// <summary>Автосохранение раздела: остальные разделы не затрагиваются.</summary>
    Task<Result<DocumentSectionDto>> FillSectionAsync(
        long documentId,
        string sectionCode,
        FillSectionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Правка снимка сведений об объекте: часть полей уточняется в документе.</summary>
    Task<Result<DocumentDetailsDto>> UpdateObjectAsync(
        long documentId,
        UpdateDocumentObjectRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentParticipantDto>>> GetParticipantsAsync(
        long documentId,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentParticipantDto>>> AddParticipantAsync(
        long documentId,
        AddParticipantRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Правка участника: роль и тип стороны не меняются — это другой участник.</summary>
    Task<Result<IReadOnlyList<DocumentParticipantDto>>> UpdateParticipantAsync(
        long documentId,
        string kindCode,
        UpdateParticipantRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentParticipantDto>>> RemoveParticipantAsync(
        long documentId,
        string kindCode,
        CancellationToken cancellationToken = default);

    /// <summary>Прогресс заполнения по каталогу полей версии схемы документа.</summary>
    Task<Result<DocumentCompletionDto>> GetCompletionAsync(
        long documentId,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentVersionDto>>> GetVersionsAsync(
        long documentId,
        CancellationToken cancellationToken = default);

    Task<Result<DocumentVersionDetailsDto>> GetVersionAsync(
        long documentId,
        int number,
        CancellationToken cancellationToken = default);

    /// <summary>Ручной снапшот текущего содержимого.</summary>
    Task<Result<DocumentVersionDto>> CreateVersionAsync(
        long documentId,
        CreateVersionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>[fix(versions-schema-xsd)] Обновить существующую версию текущим содержимым и схемой документа.</summary>
    Task<Result<DocumentVersionDto>> UpdateVersionAsync(
        long documentId,
        int number,
        UpdateVersionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>История проверок документа: свежие первыми.</summary>
    Task<Result<IReadOnlyList<DocumentCheckDto>>> GetChecksAsync(
        long documentId,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentImportHistoryDto>>> GetImportsAsync(
        long documentId, CancellationToken cancellationToken = default);

    Task<Result<DocumentImportOriginalDto>> GetImportOriginalAsync(
        long documentId, long importId, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<DocumentVersionDiffDto>>> GetVersionDiffAsync(
        long documentId, int from, int to, CancellationToken cancellationToken = default);

    /// <summary>Мягкое удаление: документ скрывается, версии и XML остаются.</summary>
    Task<Result> DeleteAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>Возврат удалённого документа в список.</summary>
    Task<Result> RestoreAsync(long documentId, CancellationToken cancellationToken = default);

    /// <summary>Восстановление версии; текущее содержимое сохраняется автоснапшотом.</summary>
    Task<Result<DocumentDetailsDto>> RestoreVersionAsync(
        long documentId,
        int number,
        CancellationToken cancellationToken = default);
}

/// <summary>Коды разделов документа: из манифеста версии, а без них — разделы ПЗ.</summary>
internal static class SchemaSections
{
    /// <summary>
    /// Разделы версии в порядке вывода. Комплект без манифеста разделов описывает
    /// пояснительную записку: у неё десять разделов, заданных доменом.
    /// </summary>
    public static IReadOnlyList<string> Codes(SchemaVersion? schema) =>
        schema is { Sections.Count: > 0 }
            ? schema.Sections
                .OrderBy(section => section.Order)
                .ThenBy(section => section.Code, StringComparer.Ordinal)
                .Select(section => section.Code)
                .ToArray()
            : DocumentSections.All.ToArray();
}

/// <summary>Подписи разделов, объявленных перечислением: нужно комплектам без манифеста.</summary>
internal static class SchemaSectionTitles
{
    /// <summary>Подпись раздела по коду из перечисления; неизвестный код возвращается как есть.</summary>
    public static string Of(string code) =>
        DocumentSections.ParseCode(code) is { } section ? DocumentSectionTitles.For(section) : code;
}

/// <summary>Каталог полей версии схемы: по нему считается прогресс заполнения.</summary>
public sealed record DocumentImportHistoryDto(
    long Id, string? FileName, string? DetectedSchemaCode, int ImportedFields,
    string Status, int WarningCount, DateTime ImportedAt, string? ImportedBy);

public sealed record DocumentImportOriginalDto(string? FileName, byte[] Content);

public sealed record DocumentVersionDiffDto(string FieldId, string State, string? From, string? To);

internal static class SchemaFields
{
    /// <summary>Поля раздела из каталога версии схемы.</summary>
    public static IReadOnlyList<SchemaField> Of(SchemaVersion? schema, DocumentSectionCode section) =>
        Of(schema, DocumentSections.ToCode(section));

    /// <summary>Поля раздела по его коду: у второго вида документа разделы свои.</summary>
    public static IReadOnlyList<SchemaField> Of(SchemaVersion? schema, string sectionCode) =>
        schema is null
            ? []
            : schema.Fields
                .Where(field => string.Equals(field.Section, sectionCode, StringComparison.OrdinalIgnoreCase))
                .OrderBy(field => field.SortOrder)
                .ToArray();
}
