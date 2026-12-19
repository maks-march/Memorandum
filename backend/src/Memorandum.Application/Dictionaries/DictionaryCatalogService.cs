using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Application.Schemas;
using Memorandum.Domain.Common;
using Memorandum.Domain.Dictionaries;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Dictionaries;

/// <summary>
/// Каталог словарей формы: общие справочники, домен и значения XSD версии схемы.
/// </summary>
/// <remarks>
/// Источник значения виден в каталоге: <c>domain</c> и <c>service</c> общие для всех
/// версий схемы, <c>xsd</c> приходит из комплекта конкретной редакции и правится
/// только перезагрузкой схемы.
/// </remarks>
public sealed class DictionaryCatalogService(
    IDictionaryRepository dictionaries,
    ISchemaVersionRepository schemas,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<DictionaryCatalogService> logger) : IDictionaryCatalogService
{
    /// <summary>Версия для значений словарей сервиса: набор общий, не схемный.</summary>
    private const string SharedVersion = "service";

    /// <summary>Виды общих справочников и их коды в каталоге.</summary>
    private static readonly (DictionaryKind Kind, string Code, string Name)[] Service =
    [
        (DictionaryKind.Region, "regions", "Субъекты РФ"),
        (DictionaryKind.Oktmo, "oktmo", "ОКТМО"),
        (DictionaryKind.Unit, "units", "Единицы измерения"),
        (DictionaryKind.TepCatalog, "tep-catalog", "Каталог ТЭП"),
    ];

    public async Task<Result<IReadOnlyList<DictionaryCatalogItemDto>>> GetCatalogAsync(
        CancellationToken cancellationToken = default)
    {
        var references = await dictionaries.GetReferencesAsync(cancellationToken);

        var xsd = references
            .GroupBy(item => item.ReferenceCode!, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new DictionaryCatalogItemDto(
                group.Key,
                SchemaDictionaries.TryGetTitle(group.Key, out var title) ? title : group.Key,
                "xsd",
                group.Count()))
            .ToArray();

        var counts = new List<DictionaryCatalogItemDto>(Service.Length);

        foreach (var (kind, code, name) in Service)
        {
            var items = await dictionaries.GetActiveAsync(kind, cancellationToken: cancellationToken);
            counts.Add(new DictionaryCatalogItemDto(code, name, "service", items.Count));
        }

        var domain = SchemaDictionaries.Domain
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new DictionaryCatalogItemDto(
                pair.Key,
                pair.Value,
                "domain",
                DomainItems(pair.Key).Count));

        return Result<IReadOnlyList<DictionaryCatalogItemDto>>.Success(
            [.. counts, .. domain, .. xsd]);
    }

    public async Task<Result<(IReadOnlyList<DictionaryValueDto> Items, string ETag)>> GetValuesAsync(
        string code,
        string? schemaCode = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = code?.Trim() ?? string.Empty;

        if (normalized.Length == 0)
            return Result<(IReadOnlyList<DictionaryValueDto>, string)>.Failure(
                Error.Business(ErrorCodes.Validation, "Код словаря обязателен."));

        // Словари домена: значения из кода, схема не нужна.
        if (SchemaDictionaries.Domain.ContainsKey(normalized))
        {
            var domain = DomainItems(normalized)
                .Select((item, index) => new DictionaryValueDto(item.Code, item.Name, null, index + 1))
                .ToArray();

            return Result<(IReadOnlyList<DictionaryValueDto>, string)>.Success((domain, Hash(domain)));
        }

        // Общие справочники сервиса: значения из таблицы, вид определяется кодом.
        foreach (var (kind, serviceCode, _) in Service)
        {
            if (!string.Equals(serviceCode, normalized, StringComparison.OrdinalIgnoreCase))
                continue;

            var items = await dictionaries.GetActiveAsync(kind, cancellationToken: cancellationToken);

            var values = items
                .Select((item, index) => new DictionaryValueDto(item.Code, item.Name, item.ParentCode, index + 1))
                .ToArray();

            return Result<(IReadOnlyList<DictionaryValueDto>, string)>.Success((values, Hash(values)));
        }

        // Значения XSD привязаны к версии схемы: у 01.06 и 01.07 они разные.
        // Названная версия — строго её значения; без версии годится редакция
        // по умолчанию, иначе то, что уже наполнено: пустой список хуже устаревшего.
        IReadOnlyList<Dictionary> scope;

        if (!string.IsNullOrWhiteSpace(schemaCode))
        {
            scope = await dictionaries.GetByReferenceAsync(normalized, schemaCode.Trim(), cancellationToken);
        }
        else
        {
            var active = await schemas.GetActiveAsync(cancellationToken: cancellationToken);
            var defaultCode = active.FirstOrDefault(version => version.IsDefault)?.Code;

            // Без версии — редакция по умолчанию, иначе всё, что наполнено:
            // пустой список хуже устаревшего, форма хотя бы покажет значения.
            scope = defaultCode is null
                ? await dictionaries.GetByReferenceAsync(normalized, cancellationToken: cancellationToken)
                : await dictionaries.GetByReferenceAsync(normalized, defaultCode, cancellationToken);

            if (scope.Count == 0)
                scope = await dictionaries.GetByReferenceAsync(normalized, cancellationToken: cancellationToken);
        }

        var referenced = scope
            .OrderBy(item => item.SortOrder)
            .ThenBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => new DictionaryValueDto(item.Code, item.Name, item.ParentCode, item.SortOrder))
            .ToArray();

        return referenced.Length > 0
            ? Result<(IReadOnlyList<DictionaryValueDto>, string)>.Success((referenced, Hash(referenced)))
            : Result<(IReadOnlyList<DictionaryValueDto>, string)>.Failure(
                Error.NotFound("Словарь", normalized));
    }

    public async Task<int> SyncAsync(
        string schemaCode,
        IReadOnlyList<SchemaDictionaryValue> values,
        string? updatedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);

        var now = timeProvider.GetUtcNow().UtcDateTime;

        // Значения принадлежат версии схемы, какой бы длинной она ни была: колонка версии
        // шире кода, чтобы «01.07» и «01.32-а3f9c21» различались, а не сливались.
        var version = schemaCode.Length <= Dictionary.VersionMaxLength
            ? schemaCode
            : schemaCode[..Dictionary.VersionMaxLength];

        var byCode = values
            .GroupBy(value => value.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);

        foreach (var (code, items) in byCode)
        {
            var existing = await dictionaries.GetByReferenceAsync(code, version, cancellationToken);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                var current = existing.FirstOrDefault(
                    entry => string.Equals(entry.Code, item.Value, StringComparison.OrdinalIgnoreCase));

                if (current is null)
                {
                    var added = Dictionary.Create(
                        DictionaryKind.Reference,
                        item.Value,
                        item.Label,
                        version,
                        now,
                        sortOrder: item.SortOrder,
                        createdBy: updatedBy);

                    added.SetReference(code, now, updatedBy);
                    await dictionaries.AddAsync(added, cancellationToken);
                    seen.Add(item.Value);
                    continue;
                }

                // Значения XSD не правятся вручную: подпись и порядок переписываются
                // из комплекта, а лишние значения удаляются ниже.
                if (!string.Equals(current.Name, item.Label, StringComparison.Ordinal))
                    current.Rename(item.Label, now, updatedBy);

                current.SetReference(code, now, updatedBy);
                current.Activate(now, updatedBy);
                seen.Add(item.Value);
            }

            foreach (var stale in existing.Where(entry => !seen.Contains(entry.Code)))
                dictionaries.Remove(stale);
        }

        var saved = await unitOfWork.TrySaveAsync(cancellationToken);

        if (saved.IsFailure)
        {
            logger.LogWarning("Справочники схемы {Code} не сохранены: {Error}", schemaCode, saved.Error.Code);
            return 0;
        }

        logger.LogInformation(
            "Справочники схемы {Code}: сохранено {Count} значений в {Dictionaries} словарях.",
            schemaCode,
            byCode.Values.Sum(items => items.Length),
            byCode.Count);

        return byCode.Values.Sum(items => items.Length);
    }

    /// <summary>Значения словарей домена: перечисления проекта, а не таблица справочника.</summary>
    private static IReadOnlyList<DictionaryValueDto> DomainItems(string code) =>
        code switch
        {
            "work-types" => Enum.GetValues<WorkType>()
                .Select((value, index) => new DictionaryValueDto(value.ToString(), WorkTypeTitle(value), null, index + 1))
                .ToArray(),
            "object-kinds" => Enum.GetValues<ObjectKind>()
                .Select((value, index) => new DictionaryValueDto(value.ToString(), ObjectKindTitle(value), null, index + 1))
                .ToArray(),
            _ => [],
        };

    private static string WorkTypeTitle(WorkType value) => value switch
    {
        WorkType.Construction => "Строительство",
        WorkType.Reconstruction => "Реконструкция",
        WorkType.MajorRepair => "Капитальный ремонт",
        WorkType.Demolition => "Снос",
        _ => value.ToString(),
    };

    private static string ObjectKindTitle(ObjectKind value) => value switch
    {
        ObjectKind.Linear => "Линейный объект",
        ObjectKind.Industrial => "Производственный объект",
        ObjectKind.NonIndustrial => "Непроизводственный объект",
        _ => value.ToString(),
    };

    /// <summary>ETag списка: хеш состава значений, а не времени ответа.</summary>
    private static string Hash(IReadOnlyList<DictionaryValueDto> items) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(
            "\n",
            items.Select(item => $"{item.Code}:{item.Name}:{item.ParentCode}:{item.SortOrder}")))));
}
