using Memorandum.Application.Common;
using Memorandum.Domain.Common;
using Memorandum.Domain.Organizations;
using Memorandum.Domain.Projects;

namespace Memorandum.Infrastructure.Seeding;

public sealed class SeedValidator : ISeedValidator
{
    /// <summary>
    /// Минимум для сидов ниже общего правила пароля: демонстрационная учётная
    /// запись вида admin/admin заводится намеренно, но пустой пароль не пройдёт.
    /// </summary>
    public const int PasswordMinLength = 5;

    /// <summary>Проверки структуры: обязательные поля, перечисления, повторы внутри файла.</summary>
    public Result Validate(SeedData data)
    {
        if (data.Organization is null)
            return Fail("В файле сидов нет организации: пользователям и проектам нужен общий контекст.");

        if (data.Users.Count == 0)
            return Fail("В файле сидов нет пользователей.");

        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var user in data.Users)
        {
            if (string.IsNullOrWhiteSpace(user.Email) || !user.Email.Contains('@'))
                return Fail($"Учётная запись «{user.FullName}»: нужен корректный email.");

            if (!emails.Add(user.Email.Trim()))
                return Fail($"Email «{user.Email}» повторяется в файле сидов.");

            if (string.IsNullOrWhiteSpace(user.FullName))
                return Fail($"Учётная запись {user.Email}: не указано ФИО.");

            if (string.IsNullOrWhiteSpace(user.Password) || user.Password.Length < PasswordMinLength)
                return Fail($"Учётная запись {user.Email}: пароль короче {PasswordMinLength} символов.");

            if (!Enum.TryParse<OrganizationRole>(user.Role, ignoreCase: true, out _))
                return Fail($"Учётная запись {user.Email}: роль должна быть OrgAdmin, Editor или Viewer.");
        }

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var version in data.SchemaVersions)
        {
            if (string.IsNullOrWhiteSpace(version.Code))
                return Fail("У версии схемы не указан код.");

            if (!codes.Add(version.Code.Trim()))
                return Fail($"Код версии схемы «{version.Code}» повторяется в файле сидов.");

            if (string.IsNullOrWhiteSpace(version.Title))
                return Fail($"У версии схемы {version.Code} не указано название.");
        }

        if (data.SchemaVersions.Count(version => version.IsDefault && version.IsActive) > 1)
            return Fail("Версия схемы по умолчанию может быть только одна.");

        var schemaCodes = data.SchemaVersions
            .Where(version => version.IsActive)
            .Select(version => version.Code!.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var project in data.Projects)
        {
            if (string.IsNullOrWhiteSpace(project.Name))
                return Fail("У проекта не указано наименование.");

            if (string.IsNullOrWhiteSpace(project.ObjectName))
                return Fail($"Проект «{project.Name}»: не указано наименование объекта.");

            if (!Enum.TryParse<WorkType>(project.WorkType, ignoreCase: true, out _))
                return Fail($"Проект «{project.Name}»: вид работ — Construction, Reconstruction, MajorRepair или Demolition.");

            if (!Enum.TryParse<ObjectKind>(project.ObjectKind, ignoreCase: true, out _))
                return Fail($"Проект «{project.Name}»: вид объекта — Linear, Industrial или NonIndustrial.");

            foreach (var document in project.Documents)
            {
                if (string.IsNullOrWhiteSpace(document.Title))
                    return Fail($"Проект «{project.Name}»: у документа не указан заголовок.");

                if (!schemaCodes.Contains(document.SchemaCode ?? string.Empty))
                    return Fail($"Документ «{document.Title}»: схемы {document.SchemaCode} нет среди активных версий файла.");
            }
        }

        return Result.Success();
    }

    private static Result Fail(string message) =>
        Result.Failure(Error.Business(ErrorCodes.Validation, message));
}
