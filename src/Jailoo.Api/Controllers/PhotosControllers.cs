using Jailoo.Application.Photos;
using Jailoo.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jailoo.Api.Controllers;

/// <summary>
/// Фото объектов и юнитов для хозяина. Порядок работы: 1) sign, 2) браузер грузит файл в Cloudinary по полученным полям,
/// 3) POST photos с public_id из ответа Cloudinary.
/// </summary>
[ApiController]
[Route("api/v1/partner/photos")]
[Authorize(Roles = "partner")]
public class PartnerPhotosController(PhotoService photos) : ControllerBase
{
    private PhotoActor Actor => new(User.GetUserId(), false);

    [HttpPost("sign")]
    public async Task<IActionResult> Sign([FromBody] SignPhotoInput input, CancellationToken ct) =>
        Ok(await photos.SignAsync(Actor, input, ct));

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] AddPhotoInput input, CancellationToken ct) =>
        StatusCode(201, await photos.AddAsync(Actor, input, ct));

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? ownerType, [FromQuery] Guid ownerId, CancellationToken ct) =>
        Ok(await photos.ListAsync(Actor, ownerType, ownerId, ct));

    [HttpPost("{id:guid}/cover")]
    public async Task<IActionResult> Cover(Guid id, CancellationToken ct) =>
        Ok(await photos.SetCoverAsync(Actor, id, ct));

    [HttpPost("reorder")]
    public async Task<IActionResult> Reorder([FromBody] ReorderPhotosInput input, CancellationToken ct) =>
        Ok(await photos.ReorderAsync(Actor, input, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await photos.DeleteAsync(Actor, id, ct);
        return NoContent();
    }
}

/// <summary>То же для админа: любые объекты и юниты, а также фото локаций (ownerType = location).</summary>
[ApiController]
[Route("api/v1/admin/photos")]
[Authorize(Roles = "admin")]
public class AdminPhotosController(PhotoService photos) : ControllerBase
{
    private PhotoActor Actor => new(User.GetUserId(), true);

    [HttpPost("sign")]
    public async Task<IActionResult> Sign([FromBody] SignPhotoInput input, CancellationToken ct) =>
        Ok(await photos.SignAsync(Actor, input, ct));

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] AddPhotoInput input, CancellationToken ct) =>
        StatusCode(201, await photos.AddAsync(Actor, input, ct));

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? ownerType, [FromQuery] Guid ownerId, CancellationToken ct) =>
        Ok(await photos.ListAsync(Actor, ownerType, ownerId, ct));

    [HttpPost("{id:guid}/cover")]
    public async Task<IActionResult> Cover(Guid id, CancellationToken ct) =>
        Ok(await photos.SetCoverAsync(Actor, id, ct));

    [HttpPost("reorder")]
    public async Task<IActionResult> Reorder([FromBody] ReorderPhotosInput input, CancellationToken ct) =>
        Ok(await photos.ReorderAsync(Actor, input, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await photos.DeleteAsync(Actor, id, ct);
        return NoContent();
    }
}
