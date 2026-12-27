using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Memorandum.Application.Abstractions;
using Memorandum.Domain.Admin;
using Memorandum.Infrastructure.Persistence;

namespace Memorandum.Api.Infrastructure.Errors;

/// <summary>
/// Последний рубеж: необработанное исключение превращается в ProblemDetails.
/// Наружу — только traceId, текст исключения виден лишь в Development.
/// </summary>
internal static class ExceptionHandlingExtensions
{
    public static void UseApiExceptionHandler(this WebApplication app) =>
        app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
        {
            var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
            var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

            logger.LogError(error, "Необработанное исключение. traceId={TraceId} path={Path}", traceId, context.Request.Path);

            // [fix(audit-2026-12-26-v2)] Сохраняем необработанные 500-ошибки в таблицу app_errors для журнала админки (ТЗ п. 5.17 #8).
            if (error is not null)
                await TryPersistAppErrorAsync(context, error, traceId, logger);

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Внутренняя ошибка сервера",
                Detail = app.Environment.IsDevelopment()
                    ? error?.ToString()
                    : "Обратитесь к администратору и сообщите traceId.",
                Instance = context.Request.Path,
            };
            problem.Extensions["traceId"] = traceId;

            await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
        }));

    private static async Task TryPersistAppErrorAsync(
        HttpContext context,
        Exception error,
        string traceId,
        ILogger logger)
    {
        try
        {
            var db = context.RequestServices.GetService<AppDbContext>();
            if (db is null)
                return;

            var timeProvider = context.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            var currentUser = context.RequestServices.GetService<ICurrentUser>();
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var code = Truncate(error.GetType().Name, AppError.CodeMaxLength);
            var path = Truncate(context.Request.Path.Value, AppError.PathMaxLength);
            var message = Truncate(string.IsNullOrWhiteSpace(error.Message) ? code : error.Message, AppError.MessageMaxLength);

            var existing = await db.AppErrors
                .OrderByDescending(e => e.LastOccurredAt)
                .FirstOrDefaultAsync(e => e.Code == code && e.Path == path && e.Message == message);

            if (existing is not null)
            {
                existing.Repeat(now);
            }
            else
            {
                db.AppErrors.Add(AppError.Create(
                    AppErrorLevel.Error,
                    code,
                    message,
                    now,
                    path: path,
                    traceId: Truncate(traceId, AppError.TraceIdMaxLength),
                    stackTrace: Truncate(error.StackTrace, AppError.StackTraceMaxLength),
                    userId: currentUser?.Id,
                    organizationId: null,
                    createdBy: currentUser?.Name));
            }

            await db.SaveChangesAsync();
        }
        catch (Exception persistEx)
        {
            logger.LogWarning(persistEx, "Не удалось записать AppError в БД. traceId={TraceId}", traceId);
        }
    }

    private static string? Truncate(string? value, int maxLength) =>
        value is null ? null : (value.Length <= maxLength ? value : value[..maxLength]);
}
