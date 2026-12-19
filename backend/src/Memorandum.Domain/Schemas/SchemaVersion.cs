using System.Security.Cryptography;
using System.Text;
using Memorandum.Domain.Common;

namespace Memorandum.Domain.Schemas;

/// <summary>
/// Версия XML-схемы Минстроя (комплект XSD/XSL и каталог полей), по которой
/// заполняются документы. Агрегат: файлы, поля и публикация меняются через него.
/// </summary>
public sealed class SchemaVersion : AuditableEntity
{
    public const int CodeMaxLength = 20;
    public const int TitleMaxLength = 300;
    public const int Sha256Length = 64;
    public const int NamespaceMaxLength = 300;
    public const int EntryPointMaxLength = 200;
    public const int CompileMessageMaxLength = 1000;

    /// <summary>Название вида документа у версии: у загруженных видов оно своё.</summary>
    public const int KindTitleMaxLength = 200;

    private readonly List<SchemaPackageFile> _packageFiles = [];
    private readonly List<SchemaFile> _files = [];
    private readonly List<SchemaField> _fields = [];
    private readonly List<SchemaSection> _sections = [];

    private SchemaVersion()
    {
    }

    /// <summary>Код версии, он же идентификатор в API: «01.07».</summary>
    public string Code { get; private set; } = null!;

    /// <summary>
    /// Вид документа, под который собран комплект: код версии уникален внутри вида,
    /// поэтому «01.07» бывает и у пояснительной записки, и у заключения.
    /// </summary>
    /// <remarks>
    /// Вид — строка, которую задаёт администратор: шаблон формы задаёт его XSD,
    /// а не перечень в коде. Форма кода проверяется доменом <see cref="Documents.DocumentKinds"/>.
    /// </remarks>
    public string Kind { get; private set; } = Documents.DocumentKinds.Default;

    /// <summary>
    /// Название вида документа в карточке и списках. Хранится у версии, потому что
    /// вид вводит администратор: сервис знает названия только встроенных видов.
    /// </summary>
    public string? KindTitle { get; private set; }

    /// <summary>Название вида: сохранённое у версии, иначе — встроенное, иначе код.</summary>
    public string TitleOfKind => KindTitle ?? Documents.DocumentKinds.ToTitle(Kind) ?? Kind;

    public string Title { get; private set; } = null!;

    /// <summary>С какой даты документы можно заполнять по этой версии.</summary>
    public DateTime EffectiveFrom { get; private set; }

    public DateTime? PublishedAt { get; private set; }

    /// <summary>Выключенная версия не предлагается для новых документов, старые открываются.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Версия по умолчанию: подставляется в форму создания документа.</summary>
    public bool IsDefault { get; private set; }

    /// <summary>Хеш загруженного комплекта: по нему видно, что файлы не подменили.</summary>
    public string? Sha256 { get; private set; }

    /// <summary>Хеш манифеста полей: клиент кеширует форму по нему.</summary>
    public string? ManifestSha256 { get; private set; }

    /// <summary>Корневой XSD комплекта: с него начинается компиляция набора схем.</summary>
    public string? EntryPoint { get; private set; }

    /// <summary>Целевое пространство имён: должно совпадать с <c>targetNamespace</c> корневого XSD.</summary>
    public string? TargetNamespace { get; private set; }

    /// <summary>Код версии в реестре Минстроя (П9.5): по нему версию находят в реестре.</summary>
    public string? RegistryCode { get; private set; }

    /// <summary>Последняя дата действия: с неё редакция заменяется следующей.</summary>
    public DateTime? EffectiveTo { get; private set; }

    /// <summary>Версия показывается организациям; служебные сборки остаются скрытыми.</summary>
    public bool IsPublic { get; private set; } = true;

    /// <summary>Итог последней компиляции комплекта: текст ошибки или отметка об успехе.</summary>
    public string? CompileMessage { get; private set; }

    public DateTime? CompiledAt { get; private set; }

    /// <summary>Файлы комплекта целиком: XSD, XSL и приложения с содержимым.</summary>
    public IReadOnlyCollection<SchemaPackageFile> PackageFiles => _packageFiles;

    public IReadOnlyCollection<SchemaFile> Files => _files;

    public IReadOnlyCollection<SchemaField> Fields => _fields;

    /// <summary>
    /// Разделы формы из манифеста; пусто — у комплекта разделы пояснительной записки,
    /// и подписи берутся из домена.
    /// </summary>
    public IReadOnlyCollection<SchemaSection> Sections => _sections;

    public static SchemaVersion Register(
        string? kind,
        string? kindTitle,
        string? code,
        string? title,
        DateTime effectiveFrom,
        DateTime utcNow,
        string? createdBy = null)
    {
        var version = new SchemaVersion
        {
            Kind = Documents.DocumentKinds.ParseOrThrow(kind),
            KindTitle = Guard.Optional(kindTitle, "Название вида документа", KindTitleMaxLength),
            Code = Guard.Required(code, "Код версии", CodeMaxLength),
            Title = Guard.Required(title, "Название версии", TitleMaxLength),
            EffectiveFrom = effectiveFrom,
            IsActive = true,
            IsDefault = false,
        };

        version.MarkCreated(utcNow, createdBy);
        return version;
    }

    public void Update(
        string? title,
        DateTime effectiveFrom,
        DateTime utcNow,
        string? updatedBy = null)
    {
        Title = Guard.Required(title, "Название версии", TitleMaxLength);
        EffectiveFrom = effectiveFrom;
        Touch(utcNow, updatedBy);
    }

    /// <summary>
    /// Название вида документа: администратор уточняет его при повторной загрузке,
    /// потому что из XSD название не выводится.
    /// </summary>
    public void RenameKind(string? kindTitle, DateTime utcNow, string? updatedBy = null)
    {
        KindTitle = Guard.Optional(kindTitle, "Название вида документа", KindTitleMaxLength);
        Touch(utcNow, updatedBy);
    }

    /// <summary>Номер правки манифеста: растёт, когда каталог полей меняется.</summary>
    public int ManifestVersion { get; private set; }

    /// <summary>
    /// Сведения реестра и срок действия: необязательные поля публикации.
    /// </summary>
    /// <remarks>
    /// Пустой <c>registryCode</c> снимает значение: версия может быть служебной
    /// и не иметь записи в реестре. Срок действия проверяется относительно начала:
    /// окончание раньше начала — ошибка ввода.
    /// </remarks>
    public void Describe(string? registryCode, DateTime? effectiveTo, bool isPublic, DateTime utcNow, string? updatedBy = null)
    {
        RegistryCode = Guard.Optional(registryCode, "Код в реестре", CodeMaxLength);
        Guard.DateRange(EffectiveFrom, effectiveTo, "Срок действия версии");

        EffectiveTo = effectiveTo;
        IsPublic = isPublic;
        Touch(utcNow, updatedBy);
    }

    /// <summary>
    /// Публикация комплекта: файлы и каталог полей приходят вместе, поэтому
    /// собираются здесь, а не по одному.
    /// </summary>
    public void Publish(
        string? sha256,
        IReadOnlyCollection<SchemaFile> files,
        IReadOnlyCollection<SchemaField> fields,
        DateTime utcNow,
        string? updatedBy = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(fields);

        if (files.Count == 0)
            throw new ValidationException(ErrorCodes.Validation, "В комплекте схемы нет файлов.");

        Sha256 = Guard.Required(sha256, "Хеш комплекта", Sha256Length);

        _files.Clear();
        _files.AddRange(files);

        _fields.Clear();
        _fields.AddRange(fields);

        PublishedAt ??= utcNow;
        Touch(utcNow, updatedBy);
    }

    /// <summary>
    /// Загрузка комплекта файлов: только целиком. Частичный комплект не компилируется,
    /// поэтому прежние файлы заменяются одним вызовом.
    /// </summary>
    public void ReplacePackage(IReadOnlyCollection<SchemaPackageFile> files, DateTime utcNow, string? updatedBy = null)
    {
        ArgumentNullException.ThrowIfNull(files);

        if (files.Count == 0)
            throw new ValidationException(ErrorCodes.Validation, "В комплекте схемы нет файлов.");

        // Скомпилированный комплект неизменяем: по нему уже могли проверить документы.
        if (PublishedAt is not null || CompiledAt is not null)
            throw new ConflictException(
                ErrorCodes.SchemaInUse,
                $"Версия {Code} опубликована: изменения оформляются новой версией схемы.");

        _packageFiles.Clear();
        _packageFiles.AddRange(files);

        // Хеш описывает именно эти файлы: при повторной загрузке до публикации
        // прежнее значение относилось бы к другому комплекту.
        Sha256 = ComputePackageHash(files);
        Touch(utcNow, updatedBy);
    }

    /// <summary>
    /// Комплект компилируется: без этого проверять документы по версии нельзя.
    /// Каталог полей публикуется здесь же — он приходит из того же архива, что XSD.
    /// </summary>
    /// <remarks>
    /// Пространство имён необязательно: выгрузка Минстроя его не объявляет, и это
    /// рабочий комплект — тогда XML собирается без пространства имён.
    /// </remarks>
    public void MarkCompiled(
        string? entryPoint,
        string? targetNamespace,
        IReadOnlyCollection<SchemaField>? fields,
        DateTime utcNow,
        string? updatedBy = null,
        string? manifestSha256 = null,
        IReadOnlyCollection<SchemaSection>? sections = null)
    {
        ArgumentNullException.ThrowIfNull(fields);

        if (fields.Count == 0)
            throw new ValidationException(ErrorCodes.Validation, "В каталоге полей схемы нет полей.");

        ManifestSha256 = Guard.Optional(manifestSha256, "Хеш манифеста", Sha256Length);
        EntryPoint = Guard.Required(entryPoint, "Корневой XSD", EntryPointMaxLength);
        TargetNamespace = Guard.Optional(targetNamespace, "Пространство имён", NamespaceMaxLength);
        CompileMessage = null;
        CompiledAt = utcNow;

        // Опубликована = скомпилирована и с каталогом полей: с этого момента комплект
        // неизменяем, повторная загрузка того же кода — конфликт.
        PublishedAt ??= utcNow;

        _fields.Clear();
        _fields.AddRange(fields);

        // Разделы — из того же манифеста: пустой список означает, что комплект
        // их не объявляет, и тогда действуют разделы пояснительной записки.
        _sections.Clear();

        if (sections is { Count: > 0 })
            _sections.AddRange(sections);

        // Манифест описан каталогом полей: номер правки меняется вместе с ним.
        ManifestVersion++;

        Touch(utcNow, updatedBy);
    }

    /// <summary>Ошибка компиляции: версия остаётся непригодной для проверки документов.</summary>
    public void MarkCompileFailed(string? message, DateTime utcNow, string? updatedBy = null)
    {
        CompileMessage = Guard.Required(message, "Ошибка компиляции", CompileMessageMaxLength);
        CompiledAt = utcNow;

        Touch(utcNow, updatedBy);
    }

    /// <summary>Версия пригодна для проверки: комплект загружен и скомпилирован.</summary>
    public bool IsRunnable => IsActive && CompiledAt is not null && CompileMessage is null && _packageFiles.Count > 0;

    /// <summary>Удаление запрещено, пока по версии есть документы.</summary>
    public void EnsureDeletable(int documentsCount)
    {
        if (documentsCount > 0)
            throw new ConflictException(
                ErrorCodes.SchemaInUse,
                $"По версии {Code} заполняется документов: {documentsCount}. Удаление запрещено.");

        if (IsDefault)
            throw new ConflictException(
                ErrorCodes.ReferenceInUse,
                $"Версия {Code} выбрана по умолчанию: сначала назначьте другую.");
    }

    public void Activate(DateTime utcNow, string? updatedBy = null)
    {
        IsActive = true;
        Touch(utcNow, updatedBy);
    }

    public void Deactivate(DateTime utcNow, string? updatedBy = null)
    {
        IsActive = false;

        // Версия по умолчанию обязана быть активной: иначе форма создания
        // документа предложит схему, которой нет.
        IsDefault = false;

        Touch(utcNow, updatedBy);
    }

    /// <summary>Версия по умолчанию одна на всю систему — прежнюю снимает вызывающий сценарий.</summary>
    public void MarkDefault(DateTime utcNow, string? updatedBy = null)
    {
        if (!IsActive)
            throw new ConflictException(
                ErrorCodes.SchemaVersionInactive,
                "Версия по умолчанию должна быть активной.");

        IsDefault = true;
        Touch(utcNow, updatedBy);
    }

    public void UnmarkDefault(DateTime utcNow, string? updatedBy = null)
    {
        if (!IsDefault)
            return;

        IsDefault = false;
        Touch(utcNow, updatedBy);
    }

    /// <summary>Хеш комплекта — хеш от упорядоченного списка «путь + хеш файла».</summary>
    private static string ComputePackageHash(IReadOnlyCollection<SchemaPackageFile> files)
    {
        var manifest = string.Join(
            "\n",
            files
                .OrderBy(file => file.Path, StringComparer.Ordinal)
                .Select(file => $"{file.Path}:{file.Sha256}"));

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest)));
    }

    /// <summary>Версия используется документом: тогда её нельзя удалить, только выключить.</summary>
    public void EnsureUnused(int documentsCount)
    {
        if (documentsCount > 0)
            throw new ConflictException(
                ErrorCodes.ReferenceInUse,
                $"По версии {Code} заполняется документов: {documentsCount}. Версию можно только выключить.");
    }
}
