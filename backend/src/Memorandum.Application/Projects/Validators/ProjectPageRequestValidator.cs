using FluentValidation;
using Memorandum.Application.Projects.Models;
using Memorandum.Domain.Projects;

namespace Memorandum.Application.Projects.Validators;

public sealed class ProjectPageRequestValidator : AbstractValidator<ProjectPageRequest>
{
    /// <summary>Предел страницы: защищает от выгрузки всей организации одним запросом.</summary>
    public const int MaxPageSize = 100;

    public ProjectPageRequestValidator()
    {
        RuleFor(request => request.Page)
            .GreaterThan(0).WithMessage("Страница начинается с 1.")
            .OverridePropertyName("page");

        RuleFor(request => request.PageSize)
            .InclusiveBetween(1, MaxPageSize)
            .WithMessage($"Размер страницы — от 1 до {MaxPageSize}.")
            .OverridePropertyName("pageSize");

        RuleFor(request => request.ResponsibleId)
            .GreaterThan(0).When(request => request.ResponsibleId is not null)
            .WithMessage("Идентификатор ответственного должен быть больше нуля.")
            .OverridePropertyName("responsibleId");

        // Пустая строка в query-строке означает «все виды работ», а не ошибку.
        RuleFor(request => request.WorkType)
            .Must(value => string.IsNullOrWhiteSpace(value) || Enum.TryParse<WorkType>(value, ignoreCase: true, out _))
            .WithMessage("Вид работ: Construction, Reconstruction, MajorRepair или Demolition.")
            .OverridePropertyName("workType");
    }
}
