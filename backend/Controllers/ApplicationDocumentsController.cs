
using AisGpo.Api.Common;
using AisGpo.Api.Domain;
using AisGpo.Api.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AisGpo.Api.Controllers;

/// <summary>
/// Контроллер формирования и скачивания
/// заявлений студентов в формате DOCX.
///
/// Доступен только пользователям с ролью STUDENT.
/// </summary>
[ApiController]
[Authorize(Roles = nameof(UserRole.STUDENT))]
[Route("api/v1")]
public sealed class ApplicationDocumentsController(
    ApplicationDocumentService service) : ControllerBase
{
    private const string DocxContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    /// <summary>
    /// Формирует заявление о вступлении
    /// в проектную группу ГПО.
    /// </summary>
    /// <param name="id">
    /// Идентификатор заявки на участие в проекте.
    /// </param>
    /// <param name="ct">
    /// Токен отмены асинхронной операции.
    /// </param>
    /// <returns>
    /// Заполненное заявление в формате DOCX.
    /// </returns>
    /// <remarks>
    /// Студент может скачать документ только
    /// на основании собственной заявки.
    /// </remarks>
    [HttpGet("applications/{id:long}/document")]
    [ProducesResponseType(
        typeof(FileContentResult),
        StatusCodes.Status200OK,
        DocxContentType)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DownloadParticipation(
        long id,
        CancellationToken ct)
    {
        var document =
            await service.GenerateParticipationAsync(
                id,
                User.GetUserId(),
                ct);

        return File(
            document,
            DocxContentType,
            $"Заявление_о_вступлении_{id}.docx");
    }

    /// <summary>
    /// Формирует заявление об исключении
    /// из проектной группы ГПО.
    /// </summary>
    /// <param name="id">
    /// Идентификатор заявки на выход из проекта.
    /// </param>
    /// <param name="ct">
    /// Токен отмены асинхронной операции.
    /// </param>
    /// <returns>
    /// Заполненное заявление в формате DOCX.
    /// </returns>
    /// <remarks>
    /// Студент может скачать документ только
    /// на основании собственной заявки на выход.
    /// </remarks>
    [HttpGet("me/project/leave-requests/{id:long}/document")]
    [ProducesResponseType(
        typeof(FileContentResult),
        StatusCodes.Status200OK,
        DocxContentType)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DownloadExclusion(
        long id,
        CancellationToken ct)
    {
        var document =
            await service.GenerateExclusionAsync(
                id,
                User.GetUserId(),
                ct);

        return File(
            document,
            DocxContentType,
            $"Заявление_об_исключении_{id}.docx");
    }
}
