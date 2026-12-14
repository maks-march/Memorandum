using Memorandum.Application.Abstractions;
using Memorandum.Application.Common;
using Memorandum.Domain.Common;
using Memorandum.Domain.Dictionaries;
using Memorandum.Domain.Documents;
using Memorandum.Domain.Interfaces;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Projects;
using Memorandum.Domain.Schemas;
using Memorandum.Domain.Users;

namespace Memorandum.Infrastructure.Seeding;

/// <summary>Наполнение базы по файлу сидов.</summary>
/// <remarks>
/// Записи создаются через домен, а не SQL-вставками: правила (уникальность ролей,
/// состав участников проекта, статусы документа) остаются в одном месте.
/// Повторный запуск ищет записи по естественным ключам и ничего не дублирует.
/// </remarks>
public sealed class SeedService(
    ISeedValidator validator,
    IUserRepository users,
    IOrganizationRepository organizations,
    IProjectRepository projects,
    IDocumentRepository documents,
    ISchemaVersionRepository schemas,
    IDictionaryRepository dictionaries,
    ICredentialRepository credentials,
    IPasswordHasher passwordHasher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ISeedService
{
    private const string Author = "seed";

    public async Task<Result<SeedReport>> RunAsync(SeedData data, CancellationToken cancellationToken = default)
    {
        var validation = validator.Validate(data);
        if (validation.IsFailure)
            return Result<SeedReport>.Failure(validation.Error);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var report = new SeedReport(0, 0, 0, 0, 0, 0, 0);

        var organization = await EnsureOrganizationAsync(data.Organization!, now, cancellationToken);
        report = report with { OrganizationsCreated = organization.Created ? 1 : 0 };

        var schemaVersions = await EnsureSchemasAsync(data.SchemaVersions, now, cancellationToken);
        report = report with { SchemaVersionsCreated = schemaVersions.Created };

        // Справочники до проектов: формы и проверка документов читают значения словарей.
        var dictionariesCreated = await EnsureDictionariesAsync(data.Dictionaries ?? [], now, cancellationToken);
        report = report with { DictionariesCreated = dictionariesCreated };

        var accounts = new Dictionary<string, User>(StringComparer.OrdinalIgnoreCase);
        var createdUsers = 0;
        var skippedUsers = 0;

        foreach (var seedUser in data.Users)
        {
            var (user, created) = await EnsureUserAsync(seedUser, organization.Organization, now, cancellationToken);
            accounts[seedUser.Email!.Trim()] = user;

            if (created)
                createdUsers++;
            else
                skippedUsers++;
        }

        // Администратор сервиса не зависит от организации: ему нужен весь сервис.
        var serviceAdmin = data.Users.FirstOrDefault(user => user.IsServiceAdmin);

        if (serviceAdmin is not null && !accounts[serviceAdmin.Email!.Trim()].IsServiceAdmin)
        {
            accounts[serviceAdmin.Email.Trim()].SetServiceAdmin(true, now, Author);
            await SaveAsync(cancellationToken);
        }

        var saved = await SaveAsync(cancellationToken);
        if (saved.IsFailure)
            return Result<SeedReport>.Failure(saved.Error);

        var author = accounts.Values.FirstOrDefault() ?? throw new InvalidOperationException("Нет пользователей.");

        var projectsCreated = 0;
        var documentsCreated = 0;

        foreach (var seedProject in data.Projects)
        {
            var (project, created, projectDocuments) = await EnsureProjectAsync(
                seedProject, organization.Organization, author, schemaVersions.Versions, now, cancellationToken);

            projectsCreated += created ? 1 : 0;
            documentsCreated += projectDocuments;

            if (!created && projectDocuments > 0)
                await SaveAsync(cancellationToken);
        }

        var final = await SaveAsync(cancellationToken);
        if (final.IsFailure)
            return Result<SeedReport>.Failure(final.Error);

        return Result<SeedReport>.Success(report with
        {
            UsersCreated = createdUsers,
            UsersSkipped = skippedUsers,
            ProjectsCreated = projectsCreated,
            DocumentsCreated = documentsCreated,
        });
    }


    /// <summary>
    /// Артефакт демо-документа: XML собирается тем же сборщиком, что и в проверке,
    /// а хеш и версия сериализатора попадают в строку выгрузки.
    /// </summary>
    private static void AddArtifact(Document document, SchemaVersion schema, DateTime now)
    {
        var check = document.LastCheck;

        if (check is not { Ok: true })
            return;

        // Порядок выгрузки задаёт скомпилированная схема, а не каталог полей:
        // комплект уже загружен в версию сида.
        var xml = Application.Documents.Xml.DocumentXmlBuilder.BuildString(
            document.DataJson,
            schema,
            Application.Documents.Xml.CompiledSchema.Compile(schema));

        document.RecordXml(
            check,
            Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(xml))),
            System.Text.Encoding.UTF8.GetByteCount(xml),
            now,
            Author,
            xml,
            Application.Documents.Xml.DocumentXmlBuilder.SerializerVersion);
    }

    /// <summary>
    /// Справочники: общие значения сервиса и значения XSD-словарей версии схемы.
    /// Повторный запуск ищет элемент по виду, коду и версии и не создаёт дубль.
    /// </summary>
    private async Task<int> EnsureDictionariesAsync(
        IReadOnlyList<SeedDictionaryItem> items,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
            return 0;

        var created = 0;

        foreach (var seed in items)
        {
            if (!Enum.TryParse<DictionaryKind>(seed.Kind, ignoreCase: true, out var kind))
                continue;

            var reference = string.IsNullOrWhiteSpace(seed.ReferenceCode) ? null : seed.ReferenceCode.Trim();
            var version = string.IsNullOrWhiteSpace(seed.Version) ? "seed" : seed.Version.Trim();

            // Значения схемы различаются по версии: у 01.06 и 01.07 свои списки.
            var existing = reference is null
                ? (await dictionaries.GetActiveAsync(kind, cancellationToken: cancellationToken))
                    .FirstOrDefault(item => string.Equals(item.Code, seed.Code, StringComparison.OrdinalIgnoreCase))
                : (await dictionaries.GetByReferenceAsync(reference, version, cancellationToken))
                    .FirstOrDefault(item => string.Equals(item.Code, seed.Code, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
                continue;

            var item = Dictionary.Create(
                kind,
                seed.Code,
                seed.Name,
                version,
                now,
                seed.ParentCode,
                seed.SortOrder,
                Author);

            if (reference is not null)
                item.SetReference(reference, now, Author);

            await dictionaries.AddAsync(item, cancellationToken);
            created++;
        }

        if (created > 0)
            await SaveAsync(cancellationToken);

        return created;
    }

    /// <summary>Замечание демо-документа со статусом «с ошибками».</summary>
    private static readonly IReadOnlyCollection<DocumentCheckIssue> SeedIssues =
    [
        new(
            DocumentIssueSeverity.Error,
            DocumentIssueCodes.RequiredMissing,
            "Не заполнено наименование объекта капитального строительства.",
            DocumentSectionCode.Object,
            "object.name",
            DocumentContour.Fields,
            "/Документ/Объект/Наименование"),
    ];

    /// <summary>Сохранение с переводом конфликта уникальности в ошибку приложения.</summary>
    /// <remarks>
    /// Сиды живут в Infrastructure и не видят внутренний помощник Application,
    /// поэтому правило перевода повторено здесь же — в одном месте.
    /// </remarks>
    private async Task<Result<int>> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return Result<int>.Success(await unitOfWork.SaveChangesAsync(cancellationToken));
        }
        catch (ConflictException exception)
        {
            return Result<int>.Failure(Error.FromDomainException(exception));
        }
    }

    /// <summary>Организация по названию: вторая такая же не нужна.</summary>
    private async Task<(Organization Organization, bool Created)> EnsureOrganizationAsync(
        SeedOrganization seed,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var name = seed.Name!.Trim();
        var existing = await organizations.FindByNameAsync(name, cancellationToken);

        if (existing is not null)
            return (existing, false);

        var organization = Organization.Create(name, now, Author);

        // Реквизиты проверяются доменом: неверные цифры в файле — понятная ошибка,
        // а не порча справочника.
        organization.ChangeDetails(
            seed.Inn, seed.Kpp, seed.Ogrn, seed.Address, now, Author);

        await organizations.AddAsync(organization, cancellationToken);

        return (organization, true);
    }

    /// <summary>Ключ версии в сиде: код уникален внутри вида документа.</summary>
    private static string Key(DocumentKind kind, string code) => $"{DocumentKinds.ToCode(kind)}:{code}";

    /// <summary>Версии схем по коду: существующие возвращаются как есть.</summary>
    private async Task<(Dictionary<string, SchemaVersion> Versions, int Created)> EnsureSchemasAsync(
        IReadOnlyList<SeedSchemaVersion> seeds,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, SchemaVersion>(StringComparer.OrdinalIgnoreCase);
        var created = 0;

        foreach (var seed in seeds)
        {
            var code = seed.Code!.Trim();
            // Вид в сиде не указан — это пояснительная записка: до разделения видов она одна.
            var kind = DocumentKinds.ParseCode(seed.Kind) ?? DocumentKinds.Default;
            var existing = await schemas.GetByCodeAsync(kind, code, cancellationToken);

            if (existing is not null)
            {
                result[Key(kind, code)] = existing;
                continue;
            }

            var version = SchemaVersion.Register(kind, code, seed.Title, seed.EffectiveFrom, now, Author);

            if (!seed.IsActive)
                version.Deactivate(now, Author);

            if (seed.IsDefault)
                version.MarkDefault(now, Author);

            await schemas.AddAsync(version, cancellationToken);
            result[Key(kind, code)] = version;
            created++;
        }

        return (result, created);
    }

    /// <summary>Учётная запись с паролем и участием в организации.</summary>
    private async Task<(User User, bool Created)> EnsureUserAsync(
        SeedUser seed,
        Organization organization,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var email = seed.Email!.Trim();
        var existing = await users.GetByNormalizedEmailAsync(EmailNormalizer.Normalize(email), cancellationToken);

        if (existing is not null)
            return (existing, false);

        var user = User.Create(email, seed.FullName, now, Author);
        user.ChangeProfile(seed.FullName, phone: null, now, Author);

        organization.AddMember(
            user,
            Enum.Parse<OrganizationRole>(seed.Role!, ignoreCase: true),
            now,
            Author,
            position: seed.Position);

        user.SetActiveOrganization(organization, now, Author);

        await users.AddAsync(user, cancellationToken);
        await credentials.AddAsync(
            Credential.Create(user, passwordHasher.Hash(seed.Password!), now, Author),
            cancellationToken);

        return (user, true);
    }

    /// <summary>Проект с участником, ответственным и документами.</summary>
    private async Task<(Project Project, bool Created, int Documents)> EnsureProjectAsync(
        SeedProject seed,
        Organization organization,
        User author,
        IReadOnlyDictionary<string, SchemaVersion> schemaVersions,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var name = seed.Name!.Trim();
        var existing = await projects.FindByNameAsync(organization.Id, name, cancellationToken);

        if (existing is not null)
            return (existing, false, 0);

        var project = Project.Create(
            organization,
            name,
            seed.ObjectName,
            Enum.Parse<WorkType>(seed.WorkType!, ignoreCase: true),
            Enum.Parse<ObjectKind>(seed.ObjectKind!, ignoreCase: true),
            now,
            addressText: seed.AddressText,
            code: seed.Code,
            createdBy: Author);

        // Ответственным можно назначить только участника проекта — сначала состав.
        project.AddMember(author.Id, organization.Id, now, Author);
        project.AssignResponsible(author.Id, now, Author);

        await projects.AddAsync(project, cancellationToken);

        var created = 0;

        foreach (var seedDocument in seed.Documents)
        {
            // Документ получает вид своей версии: отдельного поля в сиде нет.
            var schema = schemaVersions[Key(DocumentKinds.Default, seedDocument.SchemaCode!.Trim())];

            var document = Document.Create(project, organization, schema, seedDocument.Title, now, Author);

            // Содержимое до проверки: проверенный документ должен проходить проверку.
            if (seedDocument.Data is { Length: > 0 } data)
                document.ReplaceData(data, now, Author);

            // Статус задаётся результатом проверки: иначе он не воспроизводим доменом.
            if (string.Equals(seedDocument.Status, "verified", StringComparison.OrdinalIgnoreCase))
            {
                document.RecordCheck(ok: true, [], now, Author);

                // Демо-выгрузка: у проверенного документа есть артефакт,
                // скачивание работает сразу после сидов, без ручной проверки.
                if (seedDocument.Data is { Length: > 0 })
                    AddArtifact(document, schema, now);
            }

            if (string.Equals(seedDocument.Status, "has_errors", StringComparison.OrdinalIgnoreCase))
                document.RecordCheck(ok: false, SeedIssues, now, Author);

            if (string.Equals(seedDocument.Status, "archived", StringComparison.OrdinalIgnoreCase))
                document.Archive(now, Author);

            await documents.AddAsync(document, cancellationToken);
            created++;
        }

        return (project, true, created);
    }
}
