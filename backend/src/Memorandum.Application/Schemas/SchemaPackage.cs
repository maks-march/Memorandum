using Memorandum.Application.Common;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Schema;
using Memorandum.Domain.Common;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

/// <summary>Файл комплекта, прочитанный из архива.</summary>
public sealed record SchemaPackageEntry(
    SchemaFileKind Kind,
    string Path,
    string ContentType,
    byte[] Content);

/// <summary>
/// Комплект схемы из архива: файлы, корневой XSD, пространство имён и ошибка компиляции.
/// </summary>
/// <param name="Entries">Файлы комплекта в порядке путей.</param>
/// <param name="Fields">Каталог полей из <c>manifest.json</c>.</param>
/// <param name="EntryPoint">Путь к корневому XSD внутри комплекта.</param>
/// <param name="TargetNamespace">Целевое пространство имён корневого XSD.</param>
/// <param name="CompileError">Текст ошибки компиляции; <c>null</c> — набор собрался.</param>
/// <param name="ManifestSchemaCode">Код версии из манифеста: должен совпадать с кодом загрузки.</param>
/// <param name="ManifestSha256">Хеш разобранного манифеста: входит в ETag формы.</param>
/// <param name="Warnings">Замечания приёма: форма рабочая, но что-то не сохранено.</param>
/// <param name="Dictionaries">Значения справочников, выгруженные из XSD комплекта.</param>
public sealed record SchemaPackageArchive(
    IReadOnlyList<SchemaPackageEntry> Entries,
    IReadOnlyList<SchemaField> Fields,
    string? EntryPoint,
    string? TargetNamespace,
    string? CompileError,
    string? ManifestSchemaCode = null,
    string? ManifestSha256 = null,
    IReadOnlyList<string>? Warnings = null,
    IReadOnlyList<SchemaDictionaryValue>? Dictionaries = null,
    IReadOnlyList<SchemaSection>? Sections = null)
{
    public bool IsValid => CompileError is null;

    /// <summary>Код отказа: <c>ZIP_UNSAFE_PATH</c>, <c>FILE_TOO_LARGE</c>, <c>MANIFEST_*</c> или компиляция.</summary>
    public string ErrorCode { get; init; } = ErrorCodes.SchemaCompileFailed;

    /// <summary>Хеш комплекта: по нему видно, что повторная загрузка ничего не меняет.</summary>
    public string PackageHash => SchemaPackage.PackageHash(Entries);

    public IReadOnlyList<string> WarningsOrEmpty => Warnings ?? [];

    public IReadOnlyList<SchemaDictionaryValue> DictionariesOrEmpty => Dictionaries ?? [];
}

/// <summary>
/// Разбор архива комплекта схемы: распаковка, поиск корневого XSD, каталог полей
/// и компиляция <see cref="XmlSchemaSet"/>.
/// </summary>
/// <remarks>
/// Компиляция — единственная проверка, что комплект рабочий: XSD ссылаются друг
/// на друга по <c>schemaLocation</c>, поэтому набор собирается по файлам архива,
/// без обращения к сети (<see cref="XmlResolver"/> = <c>null</c>).
/// </remarks>
public static class SchemaPackage
{
    public const string ManifestName = "manifest.json";
    public const int MaxArchiveBytes = 20 * 1024 * 1024;
    public const int MaxFiles = 200;

    /// <summary>Предел одного файла после распаковки: защита от «zip-бомбы».</summary>
    public const long MaxFileBytes = 16L * 1024 * 1024;
    public const int MaxArchiveMb = MaxArchiveBytes / (1024 * 1024);

    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Читает архив и компилирует набор схем. Исключения не пробрасываются:
    /// битый архив и неработающая схема — это ответ 422, а не 500.
    /// </summary>
    public static SchemaPackageArchive Read(byte[] archive)
    {
        ArgumentNullException.ThrowIfNull(archive);

        List<SchemaPackageEntry> entries;
        SchemaManifest manifest;

        try
        {
            using var stream = new MemoryStream(archive);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

            entries = ReadEntries(zip, out var manifestJson);
            manifest = ReadManifest(manifestJson);
        }
        catch (InvalidDataException)
        {
            return Failed("Архив повреждён или это не zip.");
        }
        catch (SchemaPackageException exception)
        {
            return Failed(exception.Message);
        }

        if (entries.Count == 0)
            return Failed("В архиве нет файлов схемы.");

        if (entries.Count > MaxFiles)
            return Failed($"В комплекте больше {MaxFiles} файлов: загрузите только схему и приложения.");

        var entryPoint = FindEntryPoint(entries);

        if (entryPoint is null)
            return Failed("В комплекте нет корневого XSD: файла с xs:schema и без импорта.");

        var compileError = Compile(entries, entryPoint, out var targetNamespace);

        // Справочники нужны только у собранного комплекта: у нерабочей схемы
        // значения перечислений всё равно не примутся при проверке документа.
        var dictionaries = compileError is null
            ? SchemaDictionaries.Extract(entries, manifest.Fields)
            : [];

        return new SchemaPackageArchive(
            entries,
            manifest.Fields,
            entryPoint,
            targetNamespace,
            compileError,
            manifest.SchemaCode,
            manifest.Sha256,
            manifest.Warnings,
            dictionaries,
            manifest.Sections);
    }

    /// <summary>Хеш комплекта: от упорядоченного списка «путь + содержимое».</summary>
    public static string PackageHash(IReadOnlyList<SchemaPackageEntry> entries) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(string.Join(
                "\n",
                entries
                    .OrderBy(entry => entry.Path, StringComparer.Ordinal)
                    .Select(entry => $"{entry.Path}:{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(entry.Content))}")))));

    /// <summary>
    /// Читает комплект, уже разложенный по файлам (например, из БД), и собирает набор схем.
    /// </summary>
    /// <remarks>
    /// Хранимый комплект не содержит лишних файлов, поэтому путь угадывать не нужно:
    /// вид файла уже известен. Корневой XSD определяется так же, как при загрузке архива.
    /// </remarks>
    public static SchemaPackageArchive Read(IReadOnlyList<SchemaPackageEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (entries.Count == 0)
            return Failed("В архиве нет файлов схемы.");

        var manifest = entries
            .FirstOrDefault(entry => entry.Path.Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
            is { } manifestEntry
                ? Encoding.UTF8.GetString(manifestEntry.Content)
                : null;

        SchemaManifest parsed;

        try
        {
            parsed = ReadManifest(manifest);
        }
        catch (SchemaPackageException exception)
        {
            return Failed(exception.Message);
        }

        var entryPoint = FindEntryPoint(entries);

        if (entryPoint is null)
            return Failed("В комплекте нет корневого XSD: файла с xs:schema и без импорта.");

        var compileError = Compile(entries, entryPoint, out var targetNamespace);

        return new SchemaPackageArchive(
            entries,
            parsed.Fields,
            entryPoint,
            targetNamespace,
            compileError,
            parsed.SchemaCode,
            parsed.Sha256,
            parsed.Warnings,
            compileError is null ? SchemaDictionaries.Extract(entries, parsed.Fields) : [],
            parsed.Sections);
    }

    private static List<SchemaPackageEntry> ReadEntries(ZipArchive zip, out string? manifest)
    {
        var entries = new List<SchemaPackageEntry>();
        manifest = null;

        foreach (var entry in zip.Entries)
        {
            // Каталоги архива не файлы: у них пустое имя после последнего слеша.
            if (entry.FullName.EndsWith('/') || entry.Length == 0)
                continue;

            var path = NormalizePath(entry.FullName);

            var isManifest = path.Equals(ManifestName, StringComparison.OrdinalIgnoreCase);
            var kind = isManifest ? SchemaFileKind.Other : KindOf(path);

            // Вложенный архив: комплект — это XSD, XSL и манифест, а не упаковка архивов.
            if (!isManifest && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new SchemaPackageException(
                    $"{ErrorCodes.ZipUnsafePath}: вложенный архив «{path}» в комплекте не допускается.");

            // Всё, что не схема и не представление, в комплект не попадает: приложения
            // и справочники хранятся отдельно от каталога полей.
            if (kind is null)
                continue;

            using var content = new MemoryStream();
            using var source = entry.Open();
            source.CopyTo(content);

            var bytes = content.ToArray();

            // Сжатый архив разворачивается в память: без предела запись в 100 КБ
            // развернулась бы в гигабайты, а комплекту схемы это не нужно.
            if (bytes.Length > MaxFileBytes)
                throw new SchemaPackageException(
                    $"{ErrorCodes.FileTooLarge}: файл «{path}» больше {MaxFileBytes / (1024 * 1024)} МБ.");

            if (isManifest)
                manifest = Encoding.UTF8.GetString(bytes);

            // manifest.json остаётся в файлах комплекта: хеш версии должен описывать
            // и каталог полей, иначе подмену каталога не видно.
            entries.Add(new SchemaPackageEntry(
                kind.Value,
                path,
                isManifest ? "application/json" : ContentTypeOf(kind.Value),
                bytes));
        }

        return entries;
    }

    /// <summary>
    /// Каталог полей из манифеста: обязателен, иначе проверять документы будет не по чему.
    /// </summary>
    /// <remarks>
    /// Манифест принимается в формате схемы (<c>{schemaCode, fields: [...]}</c>) и в
    /// старом виде — просто массивом полей. Замечания приёма не мешают публикации:
    /// форма работает, но администратор видит, что не сохранено.
    /// </remarks>
    private static SchemaManifest ReadManifest(string? manifestJson)
    {
        if (string.IsNullOrWhiteSpace(manifestJson))
            throw new SchemaPackageException($"{ErrorCodes.ManifestNotFound}: в архиве нет {ManifestName}.");

        SchemaManifestDocument? document;

        try
        {
            // Два вида файла: объект схемы ({schemaCode, fields}) и просто массив полей.
            document = manifestJson.TrimStart().StartsWith('[')
                ? new SchemaManifestDocument(
                    Fields: JsonSerializer.Deserialize<SchemaManifestItem[]>(manifestJson, ManifestJson))
                : JsonSerializer.Deserialize<SchemaManifestDocument>(manifestJson, ManifestJson);
        }
        catch (JsonException exception)
        {
            throw new SchemaPackageException(
                $"{ErrorCodes.ManifestInvalid}: {ManifestName} не разбирается как JSON: {exception.Message}");
        }

        if (document?.Fields is not { Count: > 0 })
            throw new SchemaPackageException($"{ErrorCodes.ManifestInvalid}: {ManifestName} пуст, опишите хотя бы одно поле.");

        var warnings = new List<string>();
        var fields = new List<SchemaField>(document.Fields.Count);
        var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < document.Fields.Count; index++)
        {
            var item = document.Fields[index];

            // Идентификатор поля — ключ значений в содержимом документа: дубль ломает прогресс.
            if (!seen.Add(item.FieldId ?? string.Empty))
            {
                duplicates.Add(item.FieldId ?? "(без fieldId)");
                continue;
            }

            if (!Enum.TryParse<FieldKind>(item.Kind, ignoreCase: true, out var kind))
                throw new SchemaPackageException(
                    $"{ErrorCodes.ManifestInvalid}: поле «{item.FieldId}» — неизвестный kind «{item.Kind}». "
                    + $"Допустимо: {string.Join(", ", Enum.GetNames<FieldKind>())}.");

            // Разделы объявлены манифестом — сверяем с ними; у старых комплектов ПЗ
            // разделов нет, и допустимы десять разделов домена.
            var knownSections = document.Sections is { Count: > 0 }
                ? document.Sections.Select(section => section.Code ?? string.Empty).ToArray()
                : DocumentSections.All.ToArray();

            if (!knownSections.Contains(item.Section ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                throw new SchemaPackageException(
                    $"{ErrorCodes.ManifestInvalid}: поле «{item.FieldId}» — неизвестный section «{item.Section}». "
                    + $"Допустимо: {string.Join(", ", knownSections)}.");

            var format = item.Format;

            // Формат длиннее лимита колонки не сохраняем: лучше без подсказки, чем без поля.
            if (format is { Length: > SchemaField.FormatMaxLength })
            {
                warnings.Add($"Поле «{item.FieldId}»: формат длиннее {SchemaField.FormatMaxLength} символов — не сохранён.");
                format = null;
            }

            // Правила поля проверяются при приёме: нерабочее правило в каталоге
            // всплыло бы только на проверке документа, когда править некому.
            var rules = SerializeRules(item.Rules, item.FieldId, warnings);

            try
            {
                fields.Add(SchemaField.Define(
                    item.FieldId,
                    item.Section,
                    item.Label,
                    kind,
                    item.Required,
                    item.SortOrder == 0 ? index + 1 : item.SortOrder,
                    item.Dictionary,
                    format,
                    item.Hint,
                    item.Group,
                    item.XmlPath,
                    rules,
                    item.Min,
                    item.Max,
                    item.MaxLength));
            }
            catch (Domain.Common.DomainException exception)
            {
                throw new SchemaPackageException($"{ErrorCodes.ManifestInvalid}: поле «{item.FieldId}» — {exception.Message}");
            }
        }

        if (duplicates.Count > 0)
            throw new SchemaPackageException(
                $"{ErrorCodes.ManifestInvalid}: повторяющиеся fieldId — {string.Join(", ", duplicates)}.");

        // Разделы формы: комплект второго вида приходит со своими, у ПЗ их нет —
        // тогда форма собирается из десяти разделов домена.
        var sections = new List<Domain.Schemas.SchemaSection>();

        foreach (var (section, index) in (document.Sections ?? []).Select((item, index) => (item, index)))
        {
            var code = section.Code?.Trim();

            if (string.IsNullOrWhiteSpace(code))
            {
                warnings.Add($"Раздел №{index + 1} без кода — не сохранён.");
                continue;
            }

            if (sections.Any(item => string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase)))
            {
                warnings.Add($"Раздел «{code}» объявлен дважды — второй пропущен.");
                continue;
            }

            try
            {
                sections.Add(Domain.Schemas.SchemaSection.Define(
                    code,
                    section.Title,
                    section.Order == 0 ? index + 1 : section.Order));
            }
            catch (Domain.Common.DomainException exception)
            {
                warnings.Add($"Раздел «{code}» не сохранён: {exception.Message}");
            }
        }

        // Поле обязано принадлежать объявленному разделу: иначе форма его не покажет.
        if (sections.Count > 0)
        {
            var unknown = fields
                .Where(field => !sections.Any(section =>
                    string.Equals(section.Code, field.Section, StringComparison.OrdinalIgnoreCase)))
                .Select(field => field.Section)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (unknown.Length > 0)
                throw new SchemaPackageException(
                    $"{ErrorCodes.ManifestInvalid}: разделы {string.Join(", ", unknown)} не объявлены в sections. "
                    + $"Допустимо: {string.Join(", ", sections.Select(item => item.Code))}.");
        }

        return new SchemaManifest(fields, document.SchemaCode, Hash(manifestJson), warnings, sections);
    }

    /// <summary>
    /// Правила поля обратно в JSON каталога: домен хранит их строкой, а проверяет
    /// контур правил. Нерабочее правило — замечание приёма, а не отказ публикации.
    /// </summary>
    private static string? SerializeRules(
        IReadOnlyList<SchemaManifestRule>? rules,
        string? fieldId,
        List<string> warnings)
    {
        if (rules is not { Count: > 0 })
            return null;

        var declared = new List<SchemaManifestRule>(rules.Count);

        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.When))
            {
                warnings.Add($"Поле «{fieldId}»: правило без условия не сохранено.");
                continue;
            }

            declared.Add(rule);
        }

        if (declared.Count == 0)
            return null;

        return JsonSerializer.Serialize(declared, ManifestJson);
    }

    /// <summary>Хеш манифеста: клиент кеширует форму по нему.</summary>
    private static string Hash(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>
    /// Корневой XSD: схема, на которую не ссылаются другие файлы. Если таких несколько —
    /// берётся первый по алфавиту, чтобы результат не зависел от порядка в архиве.
    /// </summary>
    private static string? FindEntryPoint(IReadOnlyList<SchemaPackageEntry> entries)
    {
        var xsd = entries.Where(entry => entry.Kind == SchemaFileKind.Xsd).ToArray();

        if (xsd.Length == 0)
            return null;

        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in xsd)
        {
            foreach (var reference in References(entry.Content, entry.Path))
                referenced.Add(reference);
        }

        var roots = xsd
            .Where(entry => !referenced.Contains(entry.Path))
            .OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .ToArray();

        return roots.Length > 0 ? roots[0].Path : xsd[0].Path;
    }

    /// <summary>Пути, на которые ссылается XSD: import и include.</summary>
    private static IEnumerable<string> References(byte[] content, string path)
    {
        XmlDocument document;

        try
        {
            document = LoadXml(content);
        }
        catch (XmlException)
        {
            yield break;
        }

        var directory = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty;

        foreach (XmlNode node in document.SelectNodes("//*[local-name()='import' or local-name()='include']")!)
        {
            var location = node.Attributes?["schemaLocation"]?.Value;

            if (!string.IsNullOrWhiteSpace(location))
                yield return ResolvePath(directory, location);
        }
    }

    private static string? Compile(
        IReadOnlyList<SchemaPackageEntry> entries,
        string entryPoint,
        out string? targetNamespace)
    {
        targetNamespace = null;
        var errors = new List<string>();

        try
        {
            // Ссылки на внешние ресурсы запрещены: комплект самодостаточен.
            var set = SafeXml.SchemaSet();

            set.ValidationEventHandler += (_, args) => errors.Add($"{args.Severity}: {args.Message}");

            foreach (var entry in entries.Where(entry => entry.Kind == SchemaFileKind.Xsd))
            {
                using var stream = new MemoryStream(entry.Content);
                using var reader = XmlReader.Create(stream, SafeXml.ReaderSettings());

                set.Add(null, reader);
            }

            set.Compile();

            var root = set.Schemas().Cast<XmlSchema>().FirstOrDefault(schema => schema.SourceUri == entryPoint);
            targetNamespace = root?.TargetNamespace ?? set.Schemas().Cast<XmlSchema>().FirstOrDefault()?.TargetNamespace;

            if (errors.Count > 0)
                return Truncate(string.Join("; ", errors));

            if (string.IsNullOrWhiteSpace(targetNamespace))
                return "У корневого XSD нет targetNamespace: выгрузка XML без пространства имён невозможна.";
        }
        catch (Exception exception) when (exception is XmlSchemaException or XmlException)
        {
            return Truncate(exception.Message);
        }

        return null;
    }

    private static XmlDocument LoadXml(byte[] content)
    {
        var document = new XmlDocument { XmlResolver = null };

        using var stream = new MemoryStream(content);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });

        document.Load(reader);
        return document;
    }

    /// <summary>Путь внутри архива: прямой слеш и без «./» в начале.</summary>
    /// <summary>
    /// Путь файла внутри комплекта: только относительный путь без выхода за каталог.
    /// </summary>
    /// <remarks>
    /// Архив приходит от пользователя: абсолютный путь, <c>..</c> и диск Windows —
    /// попытка записать файл вне комплекта. Такой архив не принимается целиком
    /// (<c>ZIP_UNSAFE_PATH</c>), а не пропускается частично: иначе состав комплекта
    /// зависит от того, какие записи удалось прочитать.
    /// </remarks>
    private static string NormalizePath(string path)
    {
        var normalized = path.Replace('\\', '/').Trim();

        var unsafePath =
            normalized.Length == 0
            || normalized.StartsWith('/')
            || normalized.Contains(':')
            || normalized.Split('/').Any(part => part == "..");

        return unsafePath
            ? throw new SchemaPackageException(
                $"{ErrorCodes.ZipUnsafePath}: путь «{path}» выходит за каталог комплекта.")
            : normalized.TrimStart('.', '/');
    }

    /// <summary>Путь из <c>schemaLocation</c> относительно каталога объявляющего файла.</summary>
    private static string ResolvePath(string directory, string location)
    {
        var combined = string.IsNullOrEmpty(directory) ? location : $"{directory}/{location}";
        var parts = new List<string>();

        foreach (var part in combined.Replace('\\', '/').Split('/'))
        {
            if (part is "" or ".")
                continue;

            if (part == "..")
            {
                if (parts.Count > 0)
                    parts.RemoveAt(parts.Count - 1);

                continue;
            }

            parts.Add(part);
        }

        return string.Join('/', parts);
    }

    private static SchemaFileKind? KindOf(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".xsd" => SchemaFileKind.Xsd,
            ".xsl" or ".xslt" => SchemaFileKind.Xsl,
            _ => null,
        };

    private static string ContentTypeOf(SchemaFileKind kind) => kind switch
    {
        SchemaFileKind.Xsd => "application/xml",
        SchemaFileKind.Xsl => "application/xslt+xml",
        _ => "application/octet-stream",
    };

    private static SchemaPackageArchive Failed(string message) =>
        new([], [], null, null, Truncate(message)) { ErrorCode = CodeOf(message) };

    /// <summary>Код из текста отказа: он приходит с префиксом, иначе это ошибка компиляции.</summary>
    private static string CodeOf(string message) =>
        message.StartsWith(ErrorCodes.ZipUnsafePath, StringComparison.Ordinal) ? ErrorCodes.ZipUnsafePath
        : message.StartsWith(ErrorCodes.FileTooLarge, StringComparison.Ordinal) ? ErrorCodes.FileTooLarge
        : message.StartsWith(ErrorCodes.ManifestNotFound, StringComparison.Ordinal) ? ErrorCodes.ManifestNotFound
        : message.StartsWith(ErrorCodes.ManifestInvalid, StringComparison.Ordinal) ? ErrorCodes.ManifestInvalid
        : ErrorCodes.SchemaCompileFailed;

    private static string Truncate(string message) =>
        message.Length <= SchemaVersion.CompileMessageMaxLength
            ? message
            : message[..SchemaVersion.CompileMessageMaxLength];

    /// <summary>Ошибка разбора архива: сообщение показывается администратору сервиса.</summary>
    private sealed class SchemaPackageException(string message) : Exception(message);
}

/// <summary>Результат приёма манифеста: поля, хеш файла и замечания.</summary>
/// <param name="Fields">Поля каталога в порядке файла.</param>
/// <param name="SchemaCode">Код версии из манифеста.</param>
/// <param name="Sha256">Хеш манифеста: входит в ETag формы.</param>
/// <param name="Warnings">Замечания приёма: поле принято, но не полностью.</param>
internal sealed record SchemaManifest(
    IReadOnlyList<SchemaField> Fields,
    string? SchemaCode,
    string Sha256,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<Domain.Schemas.SchemaSection> Sections);

/// <summary>
/// Файл <c>manifest.json</c> целиком: версия схемы и каталог полей.
/// </summary>
/// <param name="SchemaCode">Код версии, должен совпадать с <c>code</c> загрузки.</param>
/// <param name="Version">Версия формата манифеста.</param>
/// <param name="GeneratedAt">Когда манифест собран.</param>
/// <param name="Fields">Поля каталога.</param>
/// <param name="Sections">Разделы формы в порядке вывода; пусто — десять разделов ПЗ.</param>
public sealed record SchemaManifestDocument(
    string? SchemaCode = null,
    int Version = 1,
    DateTime? GeneratedAt = null,
    IReadOnlyList<SchemaManifestItem>? Fields = null,
    IReadOnlyList<SchemaManifestSection>? Sections = null);

/// <summary>Раздел формы из манифеста: код, подпись и порядок.</summary>
/// <param name="Code">Код раздела: ключ содержимого документа.</param>
/// <param name="Title">Подпись раздела в форме и предпросмотре.</param>
/// <param name="Order">Порядок вывода; 0 — по порядку в файле.</param>
public sealed record SchemaManifestSection(string? Code, string? Title, int Order = 0);

/// <summary>Строка <c>manifest.json</c>: поле каталога в объявлении схемы.</summary>
/// <param name="FieldId">Идентификатор поля: «раздел.поле».</param>
/// <param name="Section">Код раздела документа.</param>
/// <param name="Label">Подпись поля в форме.</param>
/// <param name="Kind">Виджет: String, Text, Number, Date, Boolean, Reference, Table.</param>
/// <param name="Required">Поле обязательно для проверки.</param>
/// <param name="SortOrder">Порядок в разделе; 0 — по порядку в файле.</param>
/// <param name="Dictionary">Справочник для Reference и Table.</param>
/// <param name="Format">Формат значения: digits, inn, snils, date.</param>
/// <param name="Hint">Подсказка под полем.</param>
/// <param name="Group">Группа полей внутри раздела.</param>
/// <param name="XmlPath">Путь в XML, куда попадает значение.</param>
/// <param name="Rules">Условные правила поля: обязательность по условию, связь с другими полями.</param>
/// <param name="Min">Нижняя граница числа.</param>
/// <param name="Max">Верхняя граница числа.</param>
/// <param name="MaxLength">Предел длины строки.</param>
public sealed record SchemaManifestItem(
    string? FieldId,
    string? Section,
    string? Label,
    string? Kind,
    bool Required = false,
    int SortOrder = 0,
    string? Dictionary = null,
    string? Format = null,
    string? Hint = null,
    string? Group = null,
    string? XmlPath = null,
    IReadOnlyList<SchemaManifestRule>? Rules = null,
    decimal? Min = null,
    decimal? Max = null,
    int? MaxLength = null);

/// <summary>
/// Условное правило поля из манифеста: «когда выполнено условие — поле обязано быть
/// заполнено». Условие — выражение вида <c>object.objectKind == 'Linear'</c>.
/// </summary>
/// <param name="When">Условие применения правила.</param>
/// <param name="Required">При выполненном условии поле обязательно.</param>
/// <param name="Message">Текст замечания для пользователя.</param>
public sealed record SchemaManifestRule(
    string? When,
    bool Required = false,
    string? Message = null);
