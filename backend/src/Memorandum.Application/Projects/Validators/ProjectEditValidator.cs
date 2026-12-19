using FluentValidation;
using Memorandum.Application.Projects.Models;
using Memorandum.Domain.Projects;

namespace Memorandum.Application.Projects.Validators;

/// <summary>
/// Проверка запроса создания или правки проекта.
/// </summary>
/// <remarks>
/// Обязательность и длины проверяет домен по константам сущности, здесь —
/// то, что до домена не доходит: разбор перечислений и значение ссылки
/// на ответственного. Так текст ошибки про вид работ совпадает с текстом
/// домена, а не дублирует его другими словами.
/// </remarks>
public sealed class ProjectEditValidator : AbstractValidator<ProjectEditRequestFields>
{
    public ProjectEditValidator()
    {
        RuleFor(request => request.Name)
            .NotEmpty().WithMessage("Наименование проекта обязательно.")
            .MaximumLength(Project.NameMaxLength)
            .OverridePropertyName("name");

        RuleFor(request => request.ObjectName)
            .NotEmpty().WithMessage("Наименование объекта обязательно.")
            .MaximumLength(Project.ObjectNameMaxLength)
            .OverridePropertyName("objectName");

        RuleFor(request => request.AddressText)
            .MaximumLength(Project.AddressMaxLength)
            .OverridePropertyName("addressText");

        RuleFor(request => request.Code)
            .MaximumLength(Project.CodeMaxLength)
            .OverridePropertyName("code");

        RuleFor(request => request.OktmoName)
            .MaximumLength(Project.OktmoNameMaxLength)
            .OverridePropertyName("oktmoName");

        // Вид работ и тип объекта — коды домена: подписи из формы переводит интерфейс.
        RuleFor(request => request.WorkType)
            .Must(value => Enum.TryParse<WorkType>(value, ignoreCase: true, out _))
            .WithMessage($"Вид работ: допустимые значения — {string.Join(", ", ProjectKinds.WorkTypes)}.")
            .OverridePropertyName("workType");

        RuleFor(request => request.ObjectKind)
            .Must(value => Enum.TryParse<ObjectKind>(value, ignoreCase: true, out _))
            .WithMessage($"Тип объекта: допустимые значения — {string.Join(", ", ProjectKinds.ObjectKinds)}.")
            .OverridePropertyName("objectKind");

        RuleFor(request => request.ResponsibleUserId)
            .GreaterThan(0).When(request => request.ResponsibleUserId is not null)
            .WithMessage("Идентификатор ответственного должен быть больше нуля.")
            .OverridePropertyName("responsibleUserId");
    }

    /// <summary>Общая часть проверки для создания и правки: поля у запросов совпадают.</summary>
    public static ProjectEditRequestFields Fields(
        string? name,
        string? objectName,
        string? workType,
        string? objectKind,
        string? addressText,
        string? code,
        string? oktmoName,
        long? responsibleUserId) =>
        new(name, objectName, workType, objectKind, addressText, code, oktmoName, responsibleUserId);
}

/// <summary>Поля проекта, которые проверяются до вызова домена.</summary>
public sealed record ProjectEditRequestFields(
    string? Name,
    string? ObjectName,
    string? WorkType,
    string? ObjectKind,
    string? AddressText,
    string? Code,
    string? OktmoName,
    long? ResponsibleUserId);
