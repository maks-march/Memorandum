using FluentValidation;
using Memorandum.Application.Documents.Models;
using Memorandum.Domain.Documents;

namespace Memorandum.Application.Documents.Validators;

public sealed class CreateDocumentRequestValidator : AbstractValidator<CreateDocumentRequest>
{
    public CreateDocumentRequestValidator()
    {
        RuleFor(request => request.Title)
            .NotEmpty().WithMessage("Заголовок документа обязателен.")
            .MaximumLength(Document.TitleMaxLength)
            .WithMessage($"Заголовок не должен быть длиннее {Document.TitleMaxLength} символов.")
            .OverridePropertyName("title");

        RuleFor(request => request.SchemaCode)
            .NotEmpty().WithMessage("Версия схемы обязательна.")
            .MaximumLength(Domain.Schemas.SchemaVersion.CodeMaxLength)
            .WithMessage("Код версии схемы слишком длинный.")
            .OverridePropertyName("schemaCode");
    }
}
