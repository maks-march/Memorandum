using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Memorandum.Application.Administration;
using Memorandum.Application.Auth;
using Memorandum.Application.PasswordChange;
using Memorandum.Application.PasswordChange.Models;
using Memorandum.Application.PasswordChange.Validators;
using Memorandum.Application.CurrentUser;
using Memorandum.Application.Invitations;
using Memorandum.Application.Invitations.Models;
using Memorandum.Application.Invitations.Validators;
using Memorandum.Application.CurrentUser.Models;
using Memorandum.Application.CurrentUser.Validators;
using Memorandum.Application.Dictionaries;
using Memorandum.Application.Organizations;
using Memorandum.Application.Projects;
using Memorandum.Application.Projects.Models;
using Memorandum.Application.Projects.Validators;
using Memorandum.Application.Documents;
using Memorandum.Application.Documents.Models;
using Memorandum.Application.Documents.Validators;
using Memorandum.Application.Schemas;
using Memorandum.Application.Schemas.Validators;

namespace Memorandum.Application;

/// <summary>
/// Регистрация сервисов и валидаторов слоя Application.
/// Репозитории, хешер паролей и <see cref="Abstractions.ICurrentUser"/> регистрирует Infrastructure.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IPasswordChangeService, PasswordChangeService>();
        services.AddScoped<IInviteCodeService, InviteCodeService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<IProjectCardService, ProjectCardService>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<IDocumentEditorService, DocumentEditorService>();
        services.AddScoped<IDocumentValidationService, DocumentValidationService>();
        services.AddScoped<IDocumentXmlService, DocumentXmlService>();
        services.AddScoped<IDocumentPreviewService, DocumentPreviewService>();
        services.AddScoped<IDocumentAttachmentService, DocumentAttachmentService>();
        services.AddScoped<IDocumentImportService, DocumentImportService>();
        services.AddScoped<ISchemaVersionService, SchemaVersionService>();
        services.AddScoped<ISchemaPackageService, SchemaPackageService>();
        services.AddScoped<ISchemaAdminService, SchemaAdminService>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IAdminDirectoryService, AdminDirectoryService>();
        services.AddScoped<IDictionaryService, DictionaryService>();
        services.AddScoped<IDictionaryCatalogService, DictionaryCatalogService>();

        // Комплект XSD компилируется секундами: набор живёт в памяти процесса,
        // поэтому кэш — singleton, а не срез запроса.
        services.AddSingleton<Documents.Xml.SchemaSetCache>();

        services.AddScoped<IValidator<RegisterRequest>, RegisterRequestValidator>();
        services.AddScoped<IValidator<LoginRequest>, LoginRequestValidator>();
        services.AddScoped<IValidator<UpdateProfileRequest>, UpdateProfileRequestValidator>();
        services.AddScoped<IValidator<RequestInviteCodeRequest>, RequestInviteCodeRequestValidator>();
        services.AddScoped<IValidator<RequestPasswordChangeCodeRequest>, RequestPasswordChangeCodeRequestValidator>();
        services.AddScoped<IValidator<(long UserId, string? Code, string? NewPassword)>, ConfirmPasswordChangeRequestValidator>();
        services.AddScoped<IValidator<ProjectPageRequest>, ProjectPageRequestValidator>();
        services.AddScoped<IValidator<ProjectEditRequestFields>, ProjectEditValidator>();
        services.AddScoped<IValidator<DocumentPageRequest>, DocumentPageRequestValidator>();
        services.AddScoped<IValidator<CreateDocumentRequest>, CreateDocumentRequestValidator>();
        services.AddScoped<IValidator<UploadSchemaVersionRequest>, UploadSchemaVersionRequestValidator>();

        return services;
    }
}
