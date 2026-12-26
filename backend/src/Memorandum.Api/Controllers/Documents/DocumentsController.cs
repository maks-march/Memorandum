using Asp.Versioning;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Mapping;
using Memorandum.Application.Documents;
using Memorandum.Application.Documents.Models;

namespace Memorandum.Api.Controllers.Documents;

/// <summary>Пояснительные записки организации пользователя.</summary>
/// <remarks>
/// Организация берётся из участия пользователя: чужие документы недоступны
/// ни при каком наборе фильтров, включая <c>projectId</c>.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/documents")]
[Tags("Documents")]
[Authorize]
public sealed class DocumentsController(
    IDocumentService documentService,
    IDocumentEditorService editorService,
    IDocumentValidationService validationService,
    IDocumentXmlService xmlService,
    IDocumentPreviewService previewService) : ControllerBase
{
    /// <summary>Список документов с фильтрами таблицы «Все документы».</summary>
    /// <remarks>
    /// Поиск идёт по заголовку документа. Сортировка: <c>-updatedAt</c> (по умолчанию),
    /// <c>updatedAt</c>, <c>title</c>, <c>-title</c>, <c>status</c>.
    /// </remarks>
    /// <response code="200">Страница документов.</response>
    /// <response code="400">Некорректные параметры выборки.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    /// <response code="404">Проект из фильтра не найден в своей организации.</response>
    [HttpGet]
    [ProducesResponseType<PagedHttpResponse<DocumentHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List([FromQuery] DocumentPageQuery query, CancellationToken cancellationToken)
    {
        var result = await documentService.GetPageAsync(query.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.ToResponse())
            : result.Error.ToProblem(this);
    }

    /// <summary>Карточка документа: метаданные, снимок объекта, разделы, прогресс.</summary>
    /// <response code="200">Документ с частями редактора.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}")]
    [ProducesResponseType<DocumentDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.GetAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Изменить заголовок или ответственного.</summary>
    /// <remarks>
    /// Частичная правка: незаданное поле остаётся прежним. Заголовок уникален внутри
    /// проекта (409 <c>DOCUMENT_TITLE_DUPLICATE</c>), ответственный — участник проекта
    /// (400 <c>PROJECT_MEMBER_REQUIRED</c>). Архивный документ не правится (409).
    /// </remarks>
    /// <response code="200">Документ после изменений.</response>
    /// <response code="400">Некорректные поля.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">Архивный документ или занятый заголовок.</response>
    [HttpPatch("{id:long}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        long id,
        [FromBody] UpdateDocumentHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await editorService.UpdateAsync(id, request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Разделы редактора.</summary>
    /// <response code="200">Разделы с содержимым и признаком заполнения.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/sections")]
    [ProducesResponseType<IReadOnlyList<DocumentSectionHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Sections(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.GetSectionsAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DocumentSectionHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Автосохранение раздела.</summary>
    /// <remarks>
    /// Меняется только указанный раздел: остальные остаются как были. Пустое
    /// содержимое очищает раздел. Правка снимает отметку проверки — документ
    /// возвращается в <c>draft</c>, если был проверен.
    /// </remarks>
    /// <response code="200">Раздел после сохранения.</response>
    /// <response code="400">Неизвестный раздел или некорректный JSON.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpPut("{id:long}/sections/{section}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentSectionHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> FillSection(
        long id,
        string section,
        [FromBody] FillSectionHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await editorService.FillSectionAsync(id, section, new FillSectionRequest(request.DataJson), cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentSectionHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Прогресс заполнения документа.</summary>
    /// <response code="200">Проценты и разбивка по разделам.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/completion")]
    [ProducesResponseType<DocumentCompletionHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Completion(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.GetCompletionAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentCompletionHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Участники документа.</summary>
    /// <response code="200">Застройщик, проектировщик, ГИП и остальные участники.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/participants")]
    [ProducesResponseType<IReadOnlyList<DocumentParticipantHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Participants(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.GetParticipantsAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DocumentParticipantHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Изменить сведения об объекте в документе.</summary>
    /// <remarks>
    /// Снимок объекта копируется из проекта при создании записки, но уточняется здесь:
    /// в экспертизу уходит то, что заполнено в документе. Правка снимает отметку проверки.
    /// </remarks>
    /// <response code="200">Документ после изменений.</response>
    /// <response code="400">Некорректный код вида работ, типа объекта, региона или ОКТМО.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpPatch("{id:long}/object")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateObject(
        long id,
        [FromBody] UpdateDocumentObjectHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await editorService.UpdateObjectAsync(id, request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Добавить участника документа.</summary>
    /// <remarks>
    /// ГИП в документе один: повторный добавляет 409 <c>PARTICIPANT_DUPLICATE_GIP</c>.
    /// СНИЛС и НРС проверяются по формату, если указаны.
    /// </remarks>
    /// <response code="201">Участник добавлен; тело — список участников.</response>
    /// <response code="400">Неизвестная роль, тип стороны или формат СНИЛС/НРС.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">ГИП уже указан или документ в архиве.</response>
    [HttpPost("{id:long}/participants")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<IReadOnlyList<DocumentParticipantHttpResponse>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddParticipant(
        long id,
        [FromBody] AddParticipantHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await editorService.AddParticipantAsync(id, request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Created($"/api/v1/documents/{id}/participants", result.Value.Select(DocumentParticipantHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Изменить участника документа.</summary>
    /// <remarks>Роль и тип стороны не меняются: другой участник — это добавление и удаление.</remarks>
    /// <response code="200">Участники после изменений.</response>
    /// <response code="400">Некорректный формат СНИЛС или НРС.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа или такого участника нет.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpPatch("{id:long}/participants/{kind}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<IReadOnlyList<DocumentParticipantHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateParticipant(
        long id,
        string kind,
        [FromBody] UpdateParticipantHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await editorService.UpdateParticipantAsync(id, kind, request.ToRequest(), cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DocumentParticipantHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Убрать участника из документа.</summary>
    /// <response code="200">Участники после изменений.</response>
    /// <response code="400">Неизвестная роль участника.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа или такого участника нет.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpDelete("{id:long}/participants/{kind}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<IReadOnlyList<DocumentParticipantHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveParticipant(
        long id,
        string kind,
        CancellationToken cancellationToken)
    {
        var result = await editorService.RemoveParticipantAsync(id, kind, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DocumentParticipantHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Версии документа: снапшоты содержимого, свежие первыми.</summary>
    /// <response code="200">Список версий.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/versions")]
    [ProducesResponseType<IReadOnlyList<DocumentVersionHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Versions(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.GetVersionsAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value
                .Select(version => new DocumentVersionHttpResponse(
                    version.Number,
                    version.CreatedAt,
                    version.CreatedBy,
                    version.Comment,
                    version.IsAuto,
                    version.Status,
                    version.SchemaCode,
                    version.IsCurrent,
                    version.UpdatedAt))
                .ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Изменения между двумя сохранёнными версиями документа.</summary>
    [HttpGet("{id:long}/versions/diff")]
    [ProducesResponseType<IReadOnlyList<DocumentVersionDiffDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> VersionDiff(
        long id, [FromQuery] int from, [FromQuery] int to, CancellationToken cancellationToken)
    {
        var result = await editorService.GetVersionDiffAsync(id, from, to, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem(this);
    }

    /// <summary>Снять ручной снапшот содержимого.</summary>
    /// <response code="201">Версия создана.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/versions")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentVersionHttpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateVersion(
        long id,
        [FromBody] CreateVersionHttpRequest request,
        CancellationToken cancellationToken)
    {
        var result = await editorService.CreateVersionAsync(id, new CreateVersionRequest(request.Comment), cancellationToken);

        return result.IsSuccess
            ? Created($"/api/v1/documents/{id}/versions/{result.Value.Number}", new DocumentVersionHttpResponse(
                result.Value.Number,
                result.Value.CreatedAt,
                result.Value.CreatedBy,
                result.Value.Comment,
                result.Value.IsAuto,
                result.Value.Status,
                result.Value.SchemaCode,
                result.Value.IsCurrent,
                result.Value.UpdatedAt))
            : result.Error.ToProblem(this);
    }

    /// <summary>[fix(versions-schema-xsd)] Обновить существующую версию текущим содержимым и схемой документа.</summary>
    /// <response code="200">Версия обновлена.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа или версии нет.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpPut("{id:long}/versions/{number:int}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentVersionHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateVersion(
        long id,
        int number,
        [FromBody] UpdateVersionHttpRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await editorService.UpdateVersionAsync(
            id,
            number,
            new UpdateVersionRequest(request?.Comment),
            cancellationToken);

        return result.IsSuccess
            ? Ok(new DocumentVersionHttpResponse(
                result.Value.Number,
                result.Value.CreatedAt,
                result.Value.CreatedBy,
                result.Value.Comment,
                result.Value.IsAuto,
                result.Value.Status,
                result.Value.SchemaCode,
                result.Value.IsCurrent,
                result.Value.UpdatedAt))
            : result.Error.ToProblem(this);
    }

    /// <summary>Версия целиком: снимок содержимого.</summary>
    /// <response code="200">Версия и её содержимое.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа или версии нет.</response>
    [HttpGet("{id:long}/versions/{number:int}")]
    [ProducesResponseType<DocumentVersionDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Version(long id, int number, CancellationToken cancellationToken)
    {
        var result = await editorService.GetVersionAsync(id, number, cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentVersionDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Восстановить версию.</summary>
    /// <remarks>
    /// Перед восстановлением снимается автоснапшот текущего содержимого — правки
    /// не теряются бесследно.
    /// </remarks>
    /// <response code="200">Документ после восстановления.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа или версии нет.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpPost("{id:long}/versions/{number:int}/restore")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentDetailsHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RestoreVersion(long id, int number, CancellationToken cancellationToken)
    {
        var result = await editorService.RestoreVersionAsync(id, number, cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentDetailsHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Документ в архив: статус запоминается для восстановления.</summary>
    /// <response code="204">Документ в архиве.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/archive")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Archive(long id, CancellationToken cancellationToken)
    {
        var result = await documentService.ArchiveAsync(id, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }

    /// <summary>Документ из архива: возвращается статус, который был до архивации.</summary>
    /// <response code="204">Документ восстановлен.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/unarchive")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unarchive(long id, CancellationToken cancellationToken)
    {
        var result = await documentService.UnarchiveAsync(id, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }

    /// <summary>Проверить документ по схеме версии: контуры fields, rules и xsd.</summary>
    /// <remarks>
    /// Запрос необязателен: без тела проверяются все три контура, как раньше.
    /// <c>contours</c> ограничивает набор, <c>section</c> проверяет один раздел,
    /// <c>force</c> обходит кэш по версии содержимого. Ошибки проверки — нормальный
    /// результат 200 с массивом <c>errors</c>: у замечания есть контур, код, раздел,
    /// поле и путь в XML. Успешная проверка разрешает выгрузку XML; результат пишется
    /// в историю и меняет статус: <c>verified</c> или <c>has_errors</c>. Разделы без
    /// каталога полей дают предупреждение <c>PARTIAL_CHECK</c>. Архивный документ
    /// не проверяется (409).
    /// </remarks>
    /// <response code="200">Результат проверки: замечания, счётчики и контуры.</response>
    /// <response code="400">Неизвестный контур или раздел.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpPost("{id:long}/validate")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentCheckHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Validate(
        long id,
        [FromBody] ValidateDocumentHttpRequest? request,
        CancellationToken cancellationToken)
    {
        return await ValidateAsync(id, request, section: null, cancellationToken);
    }

    /// <summary>Проверить один раздел: контуры fields и rules, без XSD.</summary>
    /// <remarks>
    /// Вызывается после автосохранения раздела: полный документ гонять незачем.
    /// Схема в этом режиме не запускается — собранный XML по части данных не описывает
    /// документ. Результат пишется в историю так же, как полная проверка.
    /// </remarks>
    /// <response code="200">Результат проверки раздела.</response>
    /// <response code="400">Неизвестный контур или раздел.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа или раздела нет.</response>
    /// <response code="409">Документ в архиве.</response>
    [HttpPost("{id:long}/sections/{section}/validate")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentCheckHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ValidateSection(
        long id,
        string section,
        [FromBody] ValidateDocumentHttpRequest? request,
        CancellationToken cancellationToken)
    {
        // Разделы объявляет манифест версии схемы: проверка их состава — в Application,
        // там же, где проверяется запись раздела.
        return await ValidateAsync(id, request, section, cancellationToken);
    }

    /// <summary>Общий разбор тела проверки: неизвестный контур — ошибка 400.</summary>
    private async Task<IActionResult> ValidateAsync(
        long id,
        ValidateDocumentHttpRequest? request,
        string? section,
        CancellationToken cancellationToken)
    {
        var contours = new List<Domain.Documents.DocumentContour>();

        foreach (var code in request?.Contours ?? [])
        {
            if (DocumentContourCodes.Parse(code) is not { } contour)
                return Problem(
                    title: "Ошибка валидации",
                    detail: $"Неизвестный контур «{code}»: допустимо fields, rules, xsd.",
                    statusCode: StatusCodes.Status400BadRequest);

            contours.Add(contour);
        }

        var body = new DocumentValidationRequest(contours, section, request?.Force ?? false);
        var result = await validationService.ValidateAsync(id, body, cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentCheckHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>Сохранить XML документа по последней успешной проверке.</summary>
    /// <remarks>
    /// Файл собирается не здесь, а проверкой: артефакт — это ровно тот XML, который
    /// прошёл XSD. Повторный вызов с тем же содержимым возвращает прежний артефакт,
    /// поэтому ответ — 200. Без успешной проверки текущего содержимого — 409
    /// <c>DOCUMENT_NOT_VERIFIED</c>.
    /// </remarks>
    /// <response code="201">Артефакт сохранён: хеш, размер, версии и адрес выгрузки.</response>
    /// <response code="200">Такой файл уже сохранён: возвращается прежний артефакт.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">Документ не проверен или проверка устарела.</response>
    [HttpPost("{id:long}/xml")]
    [RequireAntiforgeryToken]
    [ProducesResponseType<DocumentXmlArtifactHttpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<DocumentXmlArtifactHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SaveXml(long id, CancellationToken cancellationToken)
    {
        var result = await xmlService.SaveAsync(id, cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        // Повторное сохранение того же файла — 200: новой выгрузки не появилось.
        Response.Headers.Location = result.Value.Location;

        return StatusCode(
            result.Value.Existed ? StatusCodes.Status200OK : StatusCodes.Status201Created,
            DocumentXmlArtifactHttpResponse.From(result.Value));
    }

    /// <summary>Посмотреть XML текущего содержимого без сохранения.</summary>
    /// <remarks>
    /// <c>text/xml</c> в браузерной вкладке, без <c>Content-Disposition</c>: файл
    /// не скачивается и в историю выгрузок не попадает. Если проверка актуальна,
    /// отдаётся XML проверки, иначе документ собирается по каталогу полей.
    /// </remarks>
    /// <response code="200">XML документа.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="422">XML не собирается по каталогу полей.</response>
    [HttpGet("{id:long}/xml")]
    [Produces("text/xml", "application/xml")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetXml(long id, CancellationToken cancellationToken)
    {
        var result = await xmlService.RenderAsync(id, cancellationToken);

        return result.IsSuccess
            ? Content(result.Value.Content, "text/xml; charset=utf-8")
            : result.Error.ToProblem(this);
    }

    /// <summary>Скачать последнюю выгрузку XML.</summary>
    /// <remarks>
    /// Отдаётся файл, сохранённый по последней успешной проверке; заголовки несут
    /// хеш, версию схемы и версию сериализатора. Если содержимое менялось после
    /// проверки, скачивание закрыто: 409 <c>DOCUMENT_NOT_VERIFIED</c>.
    /// </remarks>
    /// <response code="200">Файл XML на скачивание.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    /// <response code="409">Проверка не описывает текущее содержимое или XML не сохранён.</response>
    [HttpGet("{id:long}/xml/download")]
    [Produces("application/xml")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DownloadXml(long id, CancellationToken cancellationToken)
    {
        var result = await xmlService.DownloadAsync(id, cancellationToken);

        return result.IsSuccess ? XmlFile(result.Value) : result.Error.ToProblem(this);
    }

    /// <summary>Скачать именно ту выгрузку по хешу.</summary>
    /// <remarks>
    /// Нужна, когда в экспертизу ушёл конкретный файл: адрес приходит в ответе
    /// сохранения и в заголовках скачивания. Артефакт неизменяем, поэтому файл
    /// по хешу всегда тот же. Неизвестный хеш — 404.
    /// </remarks>
    /// <response code="200">Файл XML с указанным хешем.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа или такой выгрузки нет.</response>
    [HttpGet("{id:long}/xml/{sha256}")]
    [Produces("application/xml")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadXmlByHash(
        long id,
        string sha256,
        CancellationToken cancellationToken)
    {
        var result = await xmlService.GetByHashAsync(id, sha256, cancellationToken);

        return result.IsSuccess ? XmlFile(result.Value) : result.Error.ToProblem(this);
    }

    /// <summary>Файл XML с заголовками выгрузки: хеш, версия схемы, версия сериализатора.</summary>
    private FileContentResult XmlFile(DocumentXmlDto xml)
    {
        Response.Headers.ETag = $"\"{xml.Sha256}\"";
        Response.Headers["X-Schema-Version"] = xml.SchemaCode;
        Response.Headers["X-Serializer-Version"] = xml.SerializerVersion.ToString();
        Response.Headers.CacheControl = "private, max-age=0";

        return File(
            System.Text.Encoding.UTF8.GetBytes(xml.Content),
            "application/xml",
            xml.FileName);
    }

    /// <summary>Данные для предпросмотра пояснительной записки.</summary>
    /// <remarks>
    /// Шапка, участники и разделы по каталогу полей: подписи полей берутся из схемы,
    /// значения — из содержимого документа. Пустое поле приходит с пустым значением.
    /// XML для предпросмотра не нужен: документ может быть ещё не проверен.
    /// </remarks>
    /// <response code="200">Шапка, участники и разделы.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/preview")]
    [ProducesResponseType<DocumentPreviewHttpResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Preview(long id, CancellationToken cancellationToken)
    {
        var result = await previewService.GetAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(DocumentPreviewHttpResponse.From(result.Value))
            : result.Error.ToProblem(this);
    }

    /// <summary>HTML-предпросмотр документа.</summary>
    /// <remarks>
    /// Если в комплекте схемы есть XSL, страница строится по нему из XML проверки —
    /// печатная форма совпадает с выгрузкой. Без XSL используется серверный шаблон
    /// по каталогу полей. Внешние ресурсы не подключаются.
    /// </remarks>
    /// <response code="200">Готовая HTML-страница.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Пользователь не состоит в организации.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/preview.html")]
    [Produces("text/html")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PreviewHtml(long id, CancellationToken cancellationToken)
    {
        var result = await previewService.GetHtmlAsync(id, cancellationToken);

        if (result.IsFailure)
            return result.Error.ToProblem(this);

        Response.Headers["Content-Security-Policy"] =
            "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:";
        return Content(result.Value, "text/html; charset=utf-8");
    }

    /// <summary>История XML-импортов документа.</summary>
    [HttpGet("{id:long}/imports")]
    [ProducesResponseType<IReadOnlyList<DocumentImportHistoryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Imports(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.GetImportsAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : result.Error.ToProblem(this);
    }

    /// <summary>Исходный XML, сохранённый при импорте.</summary>
    [HttpGet("{id:long}/imports/{importId:long}/original")]
    [Produces("application/xml")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ImportOriginal(long id, long importId, CancellationToken cancellationToken)
    {
        var result = await editorService.GetImportOriginalAsync(id, importId, cancellationToken);
        return result.IsSuccess
            ? File(result.Value.Content, "application/xml", result.Value.FileName ?? "import.xml")
            : result.Error.ToProblem(this);
    }

    /// <summary>История проверок документа.</summary>
    /// <remarks>
    /// Проверки append-only: правка содержимого не удаляет прежние результаты,
    /// поэтому история показывает, что и когда не проходило.
    /// </remarks>
    /// <response code="200">Проверки, свежие первыми.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpGet("{id:long}/checks")]
    [ProducesResponseType<IReadOnlyList<DocumentCheckHttpResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Checks(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.GetChecksAsync(id, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value.Select(DocumentCheckHttpResponse.From).ToArray())
            : result.Error.ToProblem(this);
    }

    /// <summary>Удалить документ (мягко).</summary>
    /// <remarks>
    /// Документ исчезает из списков, но версии, проверки и артефакты XML остаются
    /// в базе: удаление обратимо через <c>POST /documents/{id}/restore</c>
    /// в пределах сессии восстановления. Повторный вызов — 204.
    /// </remarks>
    /// <response code="204">Документ удалён.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет удалять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpDelete("{id:long}")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.DeleteAsync(id, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }

    /// <summary>Восстановить удалённый документ.</summary>
    /// <response code="204">Документ снова в списке.</response>
    /// <response code="401">Нет cookie или сессия отозвана.</response>
    /// <response code="403">Роль не позволяет изменять документы.</response>
    /// <response code="404">Документа нет или он принадлежит другой организации.</response>
    [HttpPost("{id:long}/restore")]
    [RequireAntiforgeryToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Restore(long id, CancellationToken cancellationToken)
    {
        var result = await editorService.RestoreAsync(id, cancellationToken);

        return result.IsSuccess ? NoContent() : result.Error.ToProblem(this);
    }
}
