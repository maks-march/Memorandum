using Memorandum.Domain.Common;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Projects;

namespace Memorandum.Domain.Documents;

/// <summary>Пояснительная записка в рамках проекта.</summary>
/// <remarks>
/// Агрегат: содержимое по разделам, участники, версии, проверки, XML и импорт
/// меняются только через него. Содержимое документа — JSON по каталогу полей схемы,
/// поэтому структура полей задаётся версией схемы, а не БД.
/// </remarks>
public sealed class Document : AuditableEntity
{
    public const int TitleMaxLength = 200;

    private readonly List<DocumentParticipant> _participants = [];
    private readonly List<DocumentVersion> _versions = [];
    private readonly List<DocumentCheck> _checks = [];
    private readonly List<XmlArtifact> _xmlArtifacts = [];
    private readonly List<DocumentImport> _imports = [];
    private readonly List<DocumentAttachment> _attachments = [];

    private Document()
    {
    }

    public long OrganizationId { get; private set; }

    public Organization? Organization { get; private set; }

    public long ProjectId { get; private set; }

    public Project Project { get; private set; } = null!;

    public string Title { get; private set; } = null!;

    /// <summary>
    /// Вид документа: определён версией схемы и дальше не меняется. Нужен спискам
    /// и фильтрам, чтобы не джойнить версию на каждую строку.
    /// </summary>
    public string Kind { get; private set; } = DocumentKinds.Default;

    /// <summary>
    /// Версия схемы фиксируется при создании: смена схемы — это другой документ,
    /// иначе уже проверенный XML перестанет соответствовать содержимому.
    /// </summary>
    public long SchemaVersionId { get; private set; }

    public Schemas.SchemaVersion SchemaVersion { get; private set; } = null!;

    public DocumentStatus Status { get; private set; }

    /// <summary>Снимок полей объекта: перенесён из проекта при создании документа.</summary>
    public DocumentObjectSnapshot Object { get; private set; } = null!;

    /// <summary>Содержимое по разделам: JSON каталога полей схемы.</summary>
    public string DataJson { get; private set; } = "{}";

    /// <summary>Ответственный за документ; <c>null</c> — отвечает ответственный за проект.</summary>
    public long? ResponsibleUserId { get; private set; }

    /// <summary>Момент удаления: документ скрывается, но версии и XML остаются.</summary>
    public DateTime? DeletedAt { get; private set; }

    /// <summary>Статус до архивации: восстановление возвращает именно его.</summary>
    public DocumentStatus? StatusBeforeArchiving { get; private set; }

    /// <summary>
    /// Номер правки содержимого: растёт при каждом изменении. По нему видно,
    /// относится ли результат проверки к текущему содержимому.
    /// </summary>
    public int DataVersion { get; private set; } = 1;

    /// <summary>Номер правки, которую проверила последняя успешная проверка.</summary>
    public int? VerifiedDataVersion { get; private set; }

    public IReadOnlyCollection<DocumentParticipant> Participants => _participants;

    public IReadOnlyCollection<DocumentVersion> Versions => _versions;

    public IReadOnlyCollection<DocumentCheck> Checks => _checks;

    public IReadOnlyCollection<XmlArtifact> XmlArtifacts => _xmlArtifacts;

    public IReadOnlyCollection<DocumentImport> Imports => _imports;

    public IReadOnlyCollection<DocumentAttachment> Attachments => _attachments;

    /// <summary>Ключ файла вложения в хранилище: организация и документ задают каталог.</summary>
    public string AttachmentKey(string sha256) =>
        DocumentAttachment.StorageKeyOf(OrganizationId, Id, sha256);

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>[fix(versions-schema-xsd)] Номер текущей выбранной версии в истории документа.</summary>
    public int? ActiveVersionNumber => DocumentData.GetActiveVersionNumber(DataJson);

    /// <summary>Есть ли успешная проверка, по которой можно выгружать XML.</summary>
    public DocumentCheck? LastCheck => _checks.Count == 0
        ? null
        : _checks.MaxBy(check => check.CheckedAt);

    /// <summary>
    /// Выгрузка разрешена, только если проверено именно текущее содержимое:
    /// правка после проверки возвращает черновик, и прежний XML уже не описывает документ.
    /// </summary>
    public bool CanDownloadXml =>
        Status == DocumentStatus.Verified
        && LastCheck is { Ok: true }
        && VerifiedDataVersion == DataVersion;

    public static Document Create(
        Project project,
        Organization organization,
        Schemas.SchemaVersion schemaVersion,
        string? title,
        DateTime utcNow,
        string? createdBy = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(schemaVersion);

        if (project.IsArchived)
            throw new ConflictException(
                ErrorCodes.ProjectArchived,
                "Нельзя создать документ в архивном проекте.");

        if (!schemaVersion.IsActive)
            throw new ConflictException(
                ErrorCodes.SchemaInactive,
                $"Версия схемы {schemaVersion.Code} выключена: новые документы по ней не создаются.");

        var document = new Document
        {
            Organization = organization,
            OrganizationId = organization.Id,
            Project = project,
            ProjectId = project.Id,
            SchemaVersion = schemaVersion,
            SchemaVersionId = schemaVersion.Id,
            // Вид документа — от версии схемы: документ живёт по своему комплекту.
            Kind = schemaVersion.Kind,
            Title = Guard.Required(title, "Заголовок документа", TitleMaxLength),
            Status = DocumentStatus.Draft,
            DataJson = "{}",
            Object = DocumentObjectSnapshot.FromProject(project),
        };

        document.MarkCreated(utcNow, createdBy);
        return document;
    }

    public void Rename(string? title, DateTime utcNow, string? updatedBy = null)
    {
        EnsureNotArchived("Нельзя изменить архивный документ.");

        Title = Guard.Required(title, "Заголовок документа", TitleMaxLength);
        Touch(utcNow, updatedBy);
    }

    /// <summary>
    /// [fix(versions-schema-xsd)] Переводит документ на другую активную версию XML-схемы.
    /// Прежний результат проверки снимается, чтобы нельзя было выгрузить XML от старой схемы.
    /// </summary>
    public void ChangeSchema(Schemas.SchemaVersion schemaVersion, DateTime? utcNow = null, string? updatedBy = null)
    {
        ArgumentNullException.ThrowIfNull(schemaVersion);
        EnsureNotArchived("Нельзя изменить архивный документ.");

        if (schemaVersion.Id == SchemaVersionId)
            return;

        if (!schemaVersion.IsActive)
            throw new ConflictException(
                ErrorCodes.SchemaInactive,
                $"Версия схемы {schemaVersion.Code} выключена: перевести документ на неё нельзя.");

        SchemaVersion = schemaVersion;
        SchemaVersionId = schemaVersion.Id;
        Kind = schemaVersion.Kind;
        Reopen();
        InvalidateCheck();

        if (utcNow is { } now)
            Touch(now, updatedBy);
    }

    /// <summary>Ответственным можно назначить только участника проекта: иначе он не увидит документ.</summary>
    public void AssignResponsible(long? userId, DateTime utcNow, string? updatedBy = null)
    {
        EnsureNotArchived("Нельзя изменить архивный документ.");

        if (userId is not null && !Project.HasMember(userId.Value))
            throw new ValidationException(
                ErrorCodes.ProjectMemberRequired,
                "Ответственным можно назначить только участника проекта.");

        ResponsibleUserId = userId;
        Touch(utcNow, updatedBy);
    }

    /// <summary>Автосохранение содержимого документа целиком.</summary>
    public void ReplaceData(string? dataJson, DateTime utcNow, string? updatedBy = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        if (string.IsNullOrWhiteSpace(dataJson))
            throw new ValidationException(ErrorCodes.Required, "Содержимое документа обязательно.");

        // [fix(versions-schema-xsd)] Сохраняем указатель текущей версии при замене рабочего содержимого
        // и [fix(audit-2026-12-26)] всегда очищаем сторонний __meta во входящем JSON.
        var activeVersion = ActiveVersionNumber;
        var cleanJson = DocumentData.StripMeta(dataJson);
        DataJson = activeVersion is { } number
            ? DocumentData.WithActiveVersionNumber(cleanJson, number)
            : cleanJson;
        Reopen();
        Touch(utcNow, updatedBy);
    }

    /// <summary>Автосохранение одного раздела редактора.</summary>
    /// <summary>
    /// Содержимое раздела по строковому коду: у комплекта второго вида документа
    /// разделы свои, и перечисления для них нет.
    /// </summary>
    public string? SectionData(string code) =>
        DocumentData.Section(DataJson, code);

    public void FillSection(DocumentSectionCode section, string? dataJson, DateTime utcNow, string? updatedBy = null) =>
        FillSection(DocumentSections.ToCode(section), dataJson, utcNow, updatedBy);

    /// <summary>Запись раздела по коду из манифеста версии.</summary>
    public void FillSection(string sectionCode, string? dataJson, DateTime utcNow, string? updatedBy = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        DataJson = DocumentData.WithSection(DataJson, sectionCode, dataJson);
        Reopen();
        Touch(utcNow, updatedBy);
    }

    /// <summary>
    /// Отметка правки, сделанной через части агрегата: снимок объекта и участники.
    /// </summary>
    /// <remarks>
    /// Правило одно для любого изменения содержимого: прежний результат проверки
    /// относился к другому документу, поэтому отметка снимается и статус
    /// возвращается в <c>draft</c>.
    /// </remarks>
    public void MarkContentChanged(DateTime utcNow, string? updatedBy = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        Reopen();
        Touch(utcNow, updatedBy);
    }

    /// <summary>Содержимое раздела из общего JSON; <c>null</c> — раздел не заполнялся.</summary>
    public string? SectionData(DocumentSectionCode section) => DocumentData.Section(DataJson, section);

    public DocumentParticipant AddParticipant(
        DocumentParticipantKind kind,
        PartyType partyType,
        string? fullName,
        DateTime utcNow,
        long? organizationId = null,
        long? userId = null,
        string? position = null,
        string? snils = null,
        string? nrsNopriz = null,
        int order = 0,
        string? createdBy = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        // ГИП один: иначе в XML появляются два руководителя проекта.
        if (kind == DocumentParticipantKind.Gip && _participants.Any(p => p.Kind == DocumentParticipantKind.Gip))
            throw new ConflictException(
                ErrorCodes.ParticipantDuplicateGip,
                "ГИП уже указан: заменить участника можно только через удаление прежнего.");

        var participant = new DocumentParticipant(
            this, kind, partyType, fullName, position, snils, nrsNopriz, order, organizationId, userId, utcNow, createdBy);

        _participants.Add(participant);
        Reopen();
        return participant;
    }

    public void RemoveParticipant(DocumentParticipantKind kind, DateTime utcNow, string? updatedBy = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        var participant = _participants.FirstOrDefault(item => item.Kind == kind)
                          ?? throw new NotFoundException(ErrorCodes.NotFound, $"Участник «{kind}» не указан.");

        _participants.Remove(participant);
        Reopen();
        Touch(utcNow, updatedBy);
    }

    /// <summary>Ручной снапшот содержимого. Номер версии — следующий по порядку.</summary>
    public DocumentVersion AddVersion(
        DateTime utcNow,
        string? comment = null,
        bool isAuto = false,
        string? createdBy = null)
    {
        // [fix(audit-2026-12-26)] Запрещаем создание новых версий для архивного документа.
        EnsureContentEditable("Нельзя изменить архивный документ.");

        // [fix(versions-schema-xsd)] Фиксируем код XML-схемы внутри снимка и делаем новую версию активной.
        var snapshotJson = DocumentData.WithVersionMeta(DataJson, SchemaVersion?.Code, Kind);
        var version = new DocumentVersion(this, NextVersionNumber(), snapshotJson, Status, utcNow, comment, isAuto, createdBy);
        _versions.Add(version);
        DataJson = DocumentData.WithActiveVersionNumber(DataJson, version.Number);
        return version;
    }

    /// <summary>
    /// [fix(versions-schema-xsd)] Обновляет указанную версию текущим рабочим содержимым и текущей схемой документа,
    /// не создавая лишнюю запись в истории.
    /// </summary>
    public DocumentVersion UpdateVersion(
        int number,
        DateTime utcNow,
        string? comment = null,
        string? updatedBy = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        var version = FindVersion(number);
        var snapshotJson = DocumentData.WithVersionMeta(DataJson, SchemaVersion?.Code, Kind);
        version.UpdateSnapshot(snapshotJson, Status, utcNow, comment, updatedBy);
        DataJson = DocumentData.WithActiveVersionNumber(DataJson, version.Number);
        Touch(utcNow, updatedBy);

        return version;
    }

    public DocumentVersion FindVersion(int number) =>
        _versions.FirstOrDefault(version => version.Number == number)
        ?? throw new NotFoundException(ErrorCodes.NotFound, $"Версия {number} не найдена.");

    /// <summary>
    /// [fix(versions-schema-xsd)] Переключение на выбранную версию истории: загружает её содержимое
    /// (и при необходимости её XML-схему) и отмечает её как текущую без создания лишних автоснапшотов.
    /// </summary>
    public DocumentVersion RestoreVersion(
        int number,
        DateTime utcNow,
        string? createdBy = null,
        Schemas.SchemaVersion? targetSchema = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        var version = FindVersion(number);
        var restoredData = DocumentData.StripMeta(version.DataJson);
        DataJson = DocumentData.WithActiveVersionNumber(restoredData, version.Number);

        if (targetSchema is not null && targetSchema.Id != SchemaVersionId)
        {
            SchemaVersion = targetSchema;
            SchemaVersionId = targetSchema.Id;
            Kind = targetSchema.Kind;
            InvalidateCheck();
        }

        Reopen();
        Touch(utcNow, createdBy);

        return version;
    }

    /// <summary>
    /// Результат проверки. История проверок append-only: статус меняет последняя,
    /// выставить «проверен» вручную нельзя.
    /// </summary>
    public DocumentCheck RecordCheck(
        bool ok,
        IReadOnlyCollection<DocumentCheckIssue> issues,
        DateTime utcNow,
        string? createdBy = null,
        string? xmlText = null,
        IReadOnlyCollection<DocumentContour>? contours = null)
    {
        ArgumentNullException.ThrowIfNull(issues);

        if (IsArchived)
            throw new ConflictException(ErrorCodes.DocumentArchived, "Нельзя проверить архивный документ.");

        var check = new DocumentCheck(
            this,
            SchemaVersionId,
            ok,
            issues,
            utcNow,
            createdBy,
            xmlText,
            ContoursOf(contours),
            DataVersion);

        _checks.Add(check);

        Status = ok ? DocumentStatus.Verified : DocumentStatus.HasErrors;

        // Проверенная правка фиксируется: XML после правки не выгружается.
        if (ok)
            VerifiedDataVersion = DataVersion;

        Touch(utcNow, createdBy);

        return check;
    }

    /// <summary>Коды выполненных контуров: по ним видно, что именно проверяли.</summary>
    private static IReadOnlyList<DocumentContour> ContoursOf(IReadOnlyCollection<DocumentContour>? contours) =>
        contours is { Count: > 0 }
            ? contours.Distinct().OrderBy(contour => (int)contour).ToArray()
            : Enum.GetValues<DocumentContour>();

    /// <summary>
    /// Проверка не подтверждает документ целиком: отметка проверенной правки снимается,
    /// иначе XML выгружался бы по проверке, которой не было.
    /// </summary>
    public void InvalidateCheck()
    {
        if (VerifiedDataVersion is null)
            return;

        VerifiedDataVersion = null;

        if (Status == DocumentStatus.Verified)
            Status = DocumentStatus.Draft;
    }

    /// <summary>
    /// Вложения не влияют на XML: их правка не делает проверку устаревшей.
    /// </summary>
    /// <remarks>
    /// Вызывается после загрузки или удаления файла: отметка проверенной правки
    /// возвращается к текущей версии, и скачивание выгрузки остаётся открытым.
    /// Статус не меняется — после правки содержимого он уже сброшен в <c>draft</c>.
    /// </remarks>
    public void ConfirmCheckForAttachments(DateTime utcNow, string? updatedBy = null)
    {
        if (Status != DocumentStatus.Verified || LastCheck is not { Ok: true })
            return;

        VerifiedDataVersion = DataVersion;
        Touch(utcNow, updatedBy);
    }

    /// <summary>Артефакт XML: сохраняется только для проверенного документа.</summary>
    public XmlArtifact RecordXml(
        DocumentCheck check,
        string? sha256,
        long sizeBytes,
        DateTime utcNow,
        string? createdBy = null,
        string? content = null,
        int serializerVersion = 0)
    {
        ArgumentNullException.ThrowIfNull(check);

        if (check.DocumentId != Id || check != LastCheck && check.CheckedAt < (LastCheck?.CheckedAt ?? utcNow))
            throw new ConflictException(ErrorCodes.StaleVersion, "XML собирается по актуальной проверке документа.");

        if (!check.Ok || Status != DocumentStatus.Verified)
            throw new ConflictException(
                ErrorCodes.DocumentNotVerified,
                "XML выгружается только для документа с успешной проверкой.");

        var artifact = new XmlArtifact(
            this,
            check,
            sha256,
            sizeBytes,
            utcNow,
            createdBy,
            content,
            SchemaVersion?.Code,
            serializerVersion,
            DataVersion);
        _xmlArtifacts.Add(artifact);

        Touch(utcNow, createdBy);
        return artifact;
    }

    /// <summary>Импорт XML: исходный файл сохраняется всегда, даже при частичном переносе.</summary>
    public DocumentImport RecordImport(
        ImportStatus status,
        string? fileName,
        string? detectedSchemaCode,
        int importedFields,
        DateTime utcNow,
        IReadOnlyCollection<string>? warnings = null,
        byte[]? originalFile = null,
        string? createdBy = null)
    {
        EnsureContentEditable("Нельзя изменить архивный документ.");

        var import = new DocumentImport(
            this, fileName, detectedSchemaCode, status, importedFields, warnings ?? [], originalFile, utcNow, createdBy);

        _imports.Add(import);
        Reopen();
        return import;
    }

    /// <summary>
    /// Вложение к разделу или полю формы: файл не часть содержимого, поэтому
    /// отметка проверки не снимается — XML от него не зависит.
    /// </summary>
    public DocumentAttachment AddAttachment(
        string? fileName,
        string? contentType,
        long sizeBytes,
        string? sha256,
        DocumentSectionCode section,
        DateTime utcNow,
        string? fieldId = null,
        int? rowIndex = null,
        long? uploadedByUserId = null,
        string? createdBy = null) =>
        AddAttachment(fileName, contentType, sizeBytes, sha256, DocumentSections.ToCode(section),
            utcNow, fieldId, rowIndex, uploadedByUserId, createdBy);

    public DocumentAttachment AddAttachment(
        string? fileName,
        string? contentType,
        long sizeBytes,
        string? sha256,
        string section,
        DateTime utcNow,
        string? fieldId = null,
        int? rowIndex = null,
        long? uploadedByUserId = null,
        string? createdBy = null)
    {
        EnsureNotArchived("Нельзя изменить архивный документ.");

        if (sizeBytes <= 0 || sizeBytes > DocumentAttachment.MaxSizeBytes)
            throw new ValidationException(
                ErrorCodes.FileTooLarge,
                $"Файл больше {DocumentAttachment.MaxSizeBytes / (1024 * 1024)} МБ или пуст.");

        if (!DocumentAttachment.IsAllowedType(fileName, contentType))
            throw new ValidationException(
                ErrorCodes.FileTypeNotAllowed,
                $"Тип файла не поддерживается: допустимые расширения — {DocumentAttachment.AllowedExtensions}.");

        if (rowIndex is < 0)
            throw new ValidationException(ErrorCodes.Validation, "Номер строки не может быть отрицательным.");

        // Предел на документ: вложения — справки к разделам, а не файлохранилище.
        if (_attachments.Count >= DocumentAttachment.MaxPerDocument)
            throw new ConflictException(
                ErrorCodes.AttachmentLimit,
                $"У документа уже {DocumentAttachment.MaxPerDocument} вложений: удалите лишние.");

        var attachment = new DocumentAttachment(
            this, fileName, contentType, sizeBytes, sha256, section, fieldId, rowIndex, utcNow, uploadedByUserId, createdBy);

        _attachments.Add(attachment);
        Touch(utcNow, createdBy);
        return attachment;
    }

    /// <summary>Удаление вложения: запись исчезает целиком, файл чистит вызывающая сторона.</summary>
    public DocumentAttachment RemoveAttachment(long attachmentId, DateTime utcNow, string? updatedBy = null)
    {
        EnsureNotArchived("Нельзя изменить архивный документ.");

        var attachment = _attachments.FirstOrDefault(item => item.Id == attachmentId)
                         ?? throw new NotFoundException(ErrorCodes.NotFound, $"Вложение {attachmentId} не найдено.");

        _attachments.Remove(attachment);
        Touch(utcNow, updatedBy);
        return attachment;
    }

    public void Archive(DateTime utcNow, string? updatedBy = null)
    {
        if (IsArchived)
            return;

        StatusBeforeArchiving = Status;
        Status = DocumentStatus.Archived;
        Touch(utcNow, updatedBy);
    }

    /// <summary>Восстановление возвращает прежний статус, а не «черновик».</summary>
    public void Unarchive(DateTime utcNow, string? updatedBy = null)
    {
        if (!IsArchived)
            return;

        Status = StatusBeforeArchiving ?? DocumentStatus.Draft;
        StatusBeforeArchiving = null;
        Touch(utcNow, updatedBy);
    }

    /// <summary>Мягкое удаление: версии, проверки и артефакты остаются в БД.</summary>
    public void Delete(DateTime utcNow, string? updatedBy = null)
    {
        if (IsDeleted)
            return;

        DeletedAt = utcNow;
        Touch(utcNow, updatedBy);
    }

    public void Restore(DateTime utcNow, string? updatedBy = null)
    {
        if (!IsDeleted)
            return;

        DeletedAt = null;
        Touch(utcNow, updatedBy);
    }

    /// <summary>Архив: содержимое, участники и импорт заблокированы.</summary>
    public bool IsArchived => Status == DocumentStatus.Archived;

    /// <summary>Черновик и статусы проверки правятся; архив — нет.</summary>
    private void EnsureContentEditable(string message)
    {
        if (IsArchived)
            throw new ConflictException(ErrorCodes.DocumentArchived, message);
    }

    private void EnsureNotArchived(string message)
    {
        if (IsArchived)
            throw new ConflictException(ErrorCodes.DocumentArchived, message);
    }

    /// <summary>
    /// Правка содержимого снимает отметку проверки: прежний результат относился
    /// к другому содержимому, а выгружать устаревший XML нельзя.
    /// </summary>
    private void Reopen()
    {
        // Номер правки растёт всегда: даже черновик после проверки стал другим документом.
        DataVersion++;

        if (Status is DocumentStatus.Verified or DocumentStatus.HasErrors)
            Status = DocumentStatus.Draft;
    }

    private int NextVersionNumber() =>
        _versions.Count == 0 ? 1 : _versions.Max(version => version.Number) + 1;
}
