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

        // EffectiveFrom может быть прошедшей, текущей или будущей датой; DTO
        // уже содержит корректный DateTime, а SchemaPackageService нормализует его в UTC.

        RuleFor(request => request)
            .Must(request => !request.IsDefault || request.IsActive)
            .WithMessage("Версия по умолчанию должна быть активной.")
            .OverridePropertyName("isDefault");
    }
}
