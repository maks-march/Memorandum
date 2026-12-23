using System.Text;
using System.Xml;
using System.Xml.Schema;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas;

/// <summary>Файл комплекта: схема ровно в том виде, в каком её загрузили.</summary>
/// <param name="Kind">Вид файла: у комплекта это XSD.</param>
/// <param name="Path">Имя файла: по нему открывается скачивание.</param>
/// <param name="ContentType">Тип содержимого для ответа.</param>
/// <param name="Content">Байты файла.</param>
public sealed record SchemaPackageEntry(
    SchemaFileKind Kind,
    string Path,
    string ContentType,
    byte[] Content);

/// <summary>
/// Разобранная схема: файл, каталог полей из структуры XSD, пространство имён
/// и ошибка компиляции.
/// </summary>
/// <param name="Entries">Файлы комплекта: у схемы один XSD.</param>
/// <param name="Fields">Каталог полей, собранный по объявлениям XSD.</param>
/// <param name="EntryPoint">Имя файла схемы.</param>
/// <param name="TargetNamespace">Целевое пространство имён; <c>null</c> — схема его не объявляет.</param>
/// <param name="CompileError">Текст ошибки компиляции; <c>null</c> — набор собрался.</param>
/// <param name="Warnings">Замечания приёма: форма рабочая, но что-то не сохранено.</param>
/// <param name="Dictionaries">Значения справочников из <c>xs:enumeration</c>.</param>
/// <param name="Sections">Разделы формы: ветви структуры в порядке объявления.</param>
public sealed record SchemaPackageArchive(
    IReadOnlyList<SchemaPackageEntry> Entries,
    IReadOnlyList<SchemaField> Fields,
    string? EntryPoint,
    string? TargetNamespace,
    string? CompileError,
    IReadOnlyList<string>? Warnings = null,
    IReadOnlyList<SchemaDictionaryValue>? Dictionaries = null,
    IReadOnlyList<SchemaSection>? Sections = null)
{
    public bool IsValid => CompileError is null;

    /// <summary>Код отказа: <c>FILE_TOO_LARGE</c> или <c>SCHEMA_COMPILE_FAILED</c>.</summary>
    public string ErrorCode { get; init; } = ErrorCodes.SchemaCompileFailed;

    /// <summary>Техническая причина для серверного журнала; не возвращать клиенту.</summary>
    public string? CompileDiagnostic { get; init; }

    /// <summary>Хеш комплекта: по нему видно, что повторная загрузка ничего не меняет.</summary>
    public string PackageHash => SchemaPackage.PackageHash(Entries);

    public IReadOnlyList<string> WarningsOrEmpty => Warnings ?? [];

    public IReadOnlyList<SchemaDictionaryValue> DictionariesOrEmpty => Dictionaries ?? [];
}

/// <summary>
/// Разбор схемы документа: компиляция XSD и каталог полей из его структуры.
/// </summary>
/// <remarks>
/// Источник шаблона — только схема: путь в XML, тип, обязательность, предел длины
/// и подпись берутся из объявлений элементов, справочники — из <c>xs:enumeration</c>.
/// Поэтому загрузка принимает один файл XSD, без архива и манифеста.
/// Компиляция — единственная проверка, что схема рабочая, и она идёт без обращения
/// к сети: <see cref="XmlResolver"/> набора выключен.
/// </remarks>
public static class SchemaPackage
{
    /// <summary>Предел файла схемы: защита от гигантских выгрузок.</summary>
    public const long MaxFileBytes = 16L * 1024 * 1024;

    /// <summary>Предел каталога полей: столько полей форма ещё переживает.</summary>
    public const int MaxFields = 2000;

    /// <summary>Предел длины пути поля в XML: колонка <c>xml_path</c>.</summary>
    public const int MaxPathLength = SchemaField.XmlPathMaxLength;

    /// <summary>Предел глубины вложенности: глубже форма не читается.</summary>
    public const int MaxDepth = 64;

    /// <summary>Имя файла схемы, если в форме его не передали.</summary>
    private const string DefaultFileName = "schema.xsd";

    /// <summary>
    /// Разбирает схему: сохраняет файл, компилирует набор и собирает каталог полей.
    /// Ошибки компиляции и ожидаемые ограничения данных каталога возвращаются
    /// в <see cref="SchemaPackageArchive.CompileError"/>; непредвиденные ошибки не скрываются.
    /// </summary>
    public static SchemaPackageArchive Read(byte[] xsd, string? fileName, string? rootSection)
    {
        ArgumentNullException.ThrowIfNull(xsd);

        if (xsd.Length == 0)
            return Failed("Файл схемы пуст.");

        if (xsd.Length > MaxFileBytes)
            return Failed(
                $"Файл схемы больше {MaxFileBytes / (1024 * 1024)} МБ.",
                ErrorCodes.FileTooLarge);

        var path = FileName(fileName);
        SchemaPackageEntry[] entries =
        [
            new SchemaPackageEntry(SchemaFileKind.Xsd, path, "application/xml", xsd),
        ];

        var compileError = Compile(xsd, out var schema, out var targetNamespace, out var diagnostic);

        if (schema is null)
            return new SchemaPackageArchive(entries, [], path, null, compileError)
            {
                CompileDiagnostic = diagnostic,
            };

        // Каталог собирается и у нерабочей схемы: администратору нужно видеть,
        // что именно не разобралось, иначе ошибку компиляции не с чем сопоставить.
        SchemaCatalogResult catalog;

        try
        {
            catalog = SchemaFieldCatalog.Read(schema, rootSection);
        }
        catch (DomainException)
        {
            // Ошибка доменной проверки данных схемы — ожидаемый отказ каталога, а не сбой сервера.
            return new SchemaPackageArchive(
                entries,
                [],
                path,
                targetNamespace,
                "Не удалось построить каталог полей: данные схемы не соответствуют ограничениям.");
        }

        return new SchemaPackageArchive(
            entries,
            catalog.Fields,
            path,
            targetNamespace,
            compileError,
            catalog.Warnings,
            catalog.Dictionaries,
            catalog.Sections)
        {
            CompileDiagnostic = diagnostic,
        };
    }

    /// <summary>
    /// Разбирает комплект, уже разложенный по файлам: пересборка версии в админке.
    /// </summary>
    public static SchemaPackageArchive Read(IReadOnlyList<SchemaPackageEntry> entries, string? rootSection = null)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var xsd = entries
            .Where(entry => entry.Kind == SchemaFileKind.Xsd)
            .OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .FirstOrDefault();

        return xsd is null
            ? Failed("У версии нет файла схемы.")
            : Read(xsd.Content, xsd.Path, rootSection);
    }

    /// <summary>Хеш комплекта: от упорядоченного списка «путь + содержимое».</summary>
    public static string PackageHash(IReadOnlyList<SchemaPackageEntry> entries) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(string.Join(
                "\n",
                entries
                    .OrderBy(entry => entry.Path, StringComparer.Ordinal)
                    .Select(entry => $"{entry.Path}:{ContentHash(entry.Content)}")))));

    /// <summary>Хеш содержимого файла: SHA-256 в шестнадцатеричном виде.</summary>
    public static string ContentHash(byte[] content) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content));

    /// <summary>
    /// Компилирует схему. Пространство имён необязательно: выгрузка Минстроя его
    /// не объявляет, и это рабочий комплект — тогда XML собирается без него.
    /// </summary>
    private static string? Compile(
        byte[] xsd,
        out XmlSchema? schema,
        out string? targetNamespace,
        out string? diagnostic)
    {
        var errors = new List<string>();

        diagnostic = null;
        schema = null;
        targetNamespace = null;

        try
        {
            var set = SafeXml.SchemaSet();

            set.ValidationEventHandler += (_, args) =>
            {
                // Предупреждения набора приёму не мешают: в текст отказа идут ошибки.
                if (args.Severity == XmlSeverityType.Error)
                    errors.Add(args.Message);
            };

            using var stream = new MemoryStream(xsd);
            using var reader = XmlReader.Create(stream, SafeXml.ReaderSettings());

            schema = set.Add(null, reader);
            set.Compile();

            schema ??= set.Schemas().Cast<XmlSchema>().FirstOrDefault();
            targetNamespace = string.IsNullOrWhiteSpace(schema?.TargetNamespace) ? null : schema.TargetNamespace;
        }
        catch (Exception exception) when (exception is XmlSchemaException or XmlException)
        {
            diagnostic = exception.ToString();
            var line = exception is XmlSchemaException schemaException ? schemaException.LineNumber
                : exception is XmlException xmlException ? xmlException.LineNumber : 0;
            return line > 0
                ? $"Некорректная XML-схема (строка {line}). Проверьте объявления элементов и типов."
                : "Некорректная XML-схема. Проверьте структуру и объявления элементов и типов.";
        }

        if (errors.Count > 0)
        {
            diagnostic = string.Join(Environment.NewLine, errors.Distinct(StringComparer.Ordinal));
            return "Некорректная XML-схема: проверьте ссылки на типы, элементы и пространства имён.";
        }

        return schema is null ? "В файле нет объявления xs:schema: это не схема документа." : null;
    }

    /// <summary>Имя файла схемы: только имя без каталогов, в форме загрузки его не выбирают.</summary>
    private static string FileName(string? fileName)
    {
        var name = Path.GetFileName(fileName?.Replace('\\', '/').Trim());

        return string.IsNullOrWhiteSpace(name) ? DefaultFileName : name;
    }

    private static SchemaPackageArchive Failed(string message, string? errorCode = null) =>
        new([], [], null, null, Truncate(message))
        {
            ErrorCode = errorCode ?? ErrorCodes.SchemaCompileFailed,
        };

    private static string Truncate(string message) =>
        message.Length <= SchemaVersion.CompileMessageMaxLength
            ? message
            : message[..SchemaVersion.CompileMessageMaxLength];
}
