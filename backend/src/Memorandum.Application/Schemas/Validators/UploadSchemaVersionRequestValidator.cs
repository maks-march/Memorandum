using FluentValidation;
using Memorandum.Domain.Schemas;

namespace Memorandum.Application.Schemas.Validators;

/// <summary>Метаданные загрузки комплекта: код версии — идентификатор в API.</summary>
public sealed class UploadSchemaVersionRequestValidator : AbstractValidator<UploadSchemaVersionRequest>
{
    public UploadSchemaVersionRequestValidator()
    {
        RuleFor(request => request.Code)
            .NotEmpty().WithMessage("Код версии схемы обязателен.")
            .MaximumLength(SchemaVersion.CodeMaxLength)
            .WithMessage($"Код версии не должен быть длиннее {SchemaVersion.CodeMaxLength} символов.")
            .Matches(@"^[0-9A-Za-z._-]+$")
            .WithMessage("Код версии содержит только цифры, латиницу, точку, дефис и подчёркивание.")
            .OverridePropertyName("code");

        RuleFor(request => request.Title)
            .NotEmpty().WithMessage("Название редакции обязательно.")
            .MaximumLength(SchemaVersion.TitleMaxLength)
            .WithMessage($"Название не должно быть длиннее {SchemaVersion.TitleMaxLength} символов.")
            .OverridePropertyName("title");

        // Дата действия не может быть в прошлом больше чем на сутки: версия либо
        // действует сейчас, либо планируется. Ограничение проверяется по запросу,
        // поэтому сравнение идёт с переданным значением, а не с часами.
        RuleFor(request => request.EffectiveFrom)
            .Must(date => date is null || date.Value <= DateTime.UtcNow.AddDays(1))
            .WithMessage("Дата начала действия не может быть в прошлом.")
            .OverridePropertyName("effectiveFrom");

        RuleFor(request => request)
            .Must(request => !request.IsDefault || request.IsActive)
            .WithMessage("Версия по умолчанию должна быть активной.")
            .OverridePropertyName("isDefault");
    }
}
