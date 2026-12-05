using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Services.Classes;

namespace SocialMediaWeb.Controllers;

[Authorize]
[ApiController]
[Route("api/Media")]
public sealed class MediaController(AttachmentService attachments) : ControllerBase
{
    [HttpPost]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("uploads")]
    [RequestSizeLimit(52L * 1024 * 1024)]
    public async Task<ActionResult<AttachmentDto>> Upload(IFormFile file, CancellationToken token)
    {
        try { return Ok(await attachments.UploadAsync(User.RequireUserId(), file, token)); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
    }
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Read(Guid id, CancellationToken token)
    {
        var result = await attachments.OpenAsync(id, User.RequireUserId(), token);
        if (result == null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        return File(result.Value.Stream, result.Value.ContentType, enableRangeProcessing: true);
    }
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteUnused(Guid id, CancellationToken token) =>
        await attachments.DeleteUnusedAsync(id, User.RequireUserId(), token) ? NoContent() : NotFound();
}
