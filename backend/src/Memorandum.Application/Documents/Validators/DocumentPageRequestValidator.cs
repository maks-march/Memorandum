using FluentValidation;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Documents;

namespace Memorandum.Application.Documents.Validators;

public sealed class DocumentPageRequestValidator : AbstractValidator<DocumentPageRequest>
{
    public const int MaxPageSize = 100;

    /// <summary>Сортировки из макета и ТЗ п. 5.16: последнее изменение, дата создания, название, статус.</summary>
    // [fix(audit-2026-12-26-v2)] Разрешаем сортировку по дате создания (createdAt/-createdAt) и статусу (-status).
    public static readonly IReadOnlyCollection<string> Sorts = ["-updatedAt", "updatedAt", "-createdAt", "createdAt", "title", "-title", "status", "-status"];

    public DocumentPageRequestValidator()
    {
        RuleFor(request => request.Page)
            .GreaterThan(0).WithMessage("Страница начинается с 1.")
            .OverridePropertyName("page");

        RuleFor(request => request.PageSize)
            .InclusiveBetween(1, MaxPageSize)
            .WithMessage($"Размер страницы — от 1 до {MaxPageSize}.")
            .OverridePropertyName("pageSize");

        RuleFor(request => request.ProjectId)
            .GreaterThan(0).When(request => request.ProjectId is not null)
            .WithMessage("Идентификатор проекта должен быть больше нуля.")
            .OverridePropertyName("projectId");

        RuleFor(request => request.AuthorId)
            .GreaterThan(0).When(request => request.AuthorId is not null)
            .WithMessage("Идентификатор автора должен быть больше нуля.")
            .OverridePropertyName("authorId");

        // Пустая строка в query-строке значит «все статусы». Код статуса
        // принимается в контрактном написании (has_errors), см. DocumentStatusCodes.
        RuleFor(request => request.Status)
            .Must(value => string.IsNullOrWhiteSpace(value)
                           || DocumentStatusCodes.TryParse(value, out _))
            .WithMessage($"Статус: {string.Join(", ", DocumentStatusCodes.AllCodes)}.")
            .OverridePropertyName("status");

        RuleFor(request => request.Sort)
            .Must(value => string.IsNullOrWhiteSpace(value) || Sorts.Contains(value))
            .WithMessage($"Сортировка: {string.Join(", ", Sorts)}.")
            .OverridePropertyName("sort");
    }
}
