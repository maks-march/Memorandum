using Microsoft.AspNetCore.Mvc;

namespace Memorandum.Api.Contracts.Schemas;

/// <summary>Multipart-форма загрузки комплекта: архив и метаданные версии.</summary>
/// <remarks>
/// Поле <c>zip</c> — архив с XSD, XSL и <c>manifest.json</c>; <c>code</c> — код версии;
/// <c>title</c> — название редакции; <c>effectiveFrom</c> — дата начала действия;
/// <c>isActive</c> и <c>isDefault</c> — доступность для новых документов.
/// </remarks>
public sealed class SchemaPackageUploadForm
{
    [FromForm(Name = "zip")]
    public IFormFile? Zip { get; init; }

    [FromForm(Name = "code")]
    public string? Code { get; init; }

    /// <summary>Вид документа: code уникален внутри вида. Пусто — пояснительная записка.</summary>
    [FromForm(Name = "kind")]
    public string? Kind { get; init; }

    [FromForm(Name = "title")]
    public string? Title { get; init; }

    [FromForm(Name = "effectiveFrom")]
    public DateTime? EffectiveFrom { get; init; }

    [FromForm(Name = "isActive")]
    public bool IsActive { get; init; } = true;

    [FromForm(Name = "isDefault")]
    public bool IsDefault { get; init; }

    /// <summary>Код версии в реестре Минстроя (П9.5).</summary>
    [FromForm(Name = "registryCode")]
    public string? RegistryCode { get; init; }

    /// <summary>Последняя дата действия редакции.</summary>
    [FromForm(Name = "effectiveTo")]
    public DateTime? EffectiveTo { get; init; }

    /// <summary>Версия видна организациям; необязательное поле, по умолчанию — видна.</summary>
    [FromForm(Name = "isPublic")]
    public bool? IsPublic { get; init; }
}

/// <summary>Форма правки сведений версии: код реестра, срок действия, публичность.</summary>
/// <remarks>
/// Пустые поля остаются прежними: правка частичная, комплект так не меняется.
/// </remarks>
public sealed class SchemaVersionEditForm
{
    /// <summary>Вид документа: уточняет версию, если код есть у нескольких видов.</summary>
    [FromForm(Name = "kind")]
    public string? Kind { get; init; }

    [FromForm(Name = "registryCode")]
    public string? RegistryCode { get; init; }

    [FromForm(Name = "effectiveTo")]
    public DateTime? EffectiveTo { get; init; }

    [FromForm(Name = "isPublic")]
    public bool? IsPublic { get; init; }
}
