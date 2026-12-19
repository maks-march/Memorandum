using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Memorandum.Api.Contracts;
using Memorandum.Api.Contracts.Documents;
using Memorandum.Api.Contracts.Projects;

namespace Memorandum.Api.Controllers.Mocks;

/// <summary>Заглушки проектов.</summary>
/// <remarks>
/// Только чтение: фронт получает ответы той же формы, что у реальных эндпоинтов,
/// и работает без БД. Запросы, меняющие данные, здесь не повторяются.
/// </remarks>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/mocks/projects")]
[Tags("Mocks")]
[AllowAnonymous]
public sealed class ProjectsMockController : ControllerBase
{
    private static readonly DateTime Now = new(2026, 9, 3, 8, 0, 0, DateTimeKind.Utc);

    private static ProjectHttpResponse Project(long id) =>
        new(
            id,
            "Жилой комплекс № 1",
            "Многоквартирный жилой дом",
            "Construction",
            "NonIndustrial",
            "г. Екатеринбург, ул. Ленина, 15",
            "66",
            "65701000",
            "город Екатеринбург",
            "1234-ПЗ",
            new Contracts.Projects.UserRefHttpResponse(2, "Петров Иван Сергеевич"),
            IsArchived: false,
            DocumentsCount: 3,
            Now);

    private static IReadOnlyList<ProjectHttpResponse> Projects() =>
        [
            Project(1),
            Project(2) with
            {
                Name = "Реконструкция корпуса",
                ObjectName = "Корпус № 2",
                WorkType = "Reconstruction",
                ObjectKind = "Linear",
                IsArchived = true,
                DocumentsCount = 1,
            },
        ];

    /// <summary>Список проектов организации.</summary>
    /// <response code="200">Два проекта, один в архиве.</response>
    [HttpGet]
    [ProducesResponseType<PagedHttpResponse<ProjectHttpResponse>>(StatusCodes.Status200OK)]
    public ActionResult<PagedHttpResponse<ProjectHttpResponse>> List() =>
        Ok(PagedHttpResponse<ProjectHttpResponse>.Mock(Projects()));

    /// <summary>Карточка проекта.</summary>
    /// <response code="200">Проект и счётчики документов.</response>
    [HttpGet("{id:long}")]
    [ProducesResponseType<ProjectDetailsHttpResponse>(StatusCodes.Status200OK)]
    public ActionResult<ProjectDetailsHttpResponse> Get(long id) =>
        Ok(new ProjectDetailsHttpResponse(
            Project(id),
            new ProjectDocumentsCountHttpResponse(Total: 3, Draft: 1, Verified: 1, HasErrors: 0, Archived: 1)));

    /// <summary>Документы проекта.</summary>
    /// <response code="200">Четыре документа в разных статусах.</response>
    [HttpGet("{id:long}/documents")]
    [ProducesResponseType<PagedHttpResponse<DocumentHttpResponse>>(StatusCodes.Status200OK)]
    public ActionResult<PagedHttpResponse<DocumentHttpResponse>> Documents(long id) =>
        Ok(PagedHttpResponse<DocumentHttpResponse>.Mock(DocumentHttpResponse.MockList()));
}
