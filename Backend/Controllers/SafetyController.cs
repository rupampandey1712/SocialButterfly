using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Classes;

namespace SocialMediaWeb.Controllers;

/// <summary>Member safety tools: report content or accounts, and block people.</summary>
[ApiController, Authorize]
public sealed class SafetyController(ModerationService moderation, BlockService blocks) : ControllerBase
{
    /// <summary>Reasons and target types the client can offer.</summary>
    [HttpGet("api/Reports/options")]
    public IActionResult Options() => Ok(new { targets = ReportTargets.All, reasons = ReportReasons.All });

    [HttpPost("api/Reports"), EnableRateLimiting("writes")]
    public async Task<IActionResult> Report(CreateReportDto dto, CancellationToken token)
    {
        try
        {
            var id = await moderation.CreateReportAsync(User.RequireUserId(), dto, token);
            return Ok(new { id, message = "Thanks for letting us know. Our team will review this report." });
        }
        catch (KeyNotFoundException ex) { return NotFound(ex.Message); }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
    }

    [HttpGet("api/Blocks")]
    public async Task<IActionResult> Blocked(CancellationToken token) => Ok(await blocks.ListAsync(User.RequireUserId(), token));

    [HttpPost("api/Blocks/{userId:int}"), EnableRateLimiting("writes")]
    public async Task<IActionResult> Block(int userId, CancellationToken token)
    {
        try
        {
            await blocks.BlockAsync(User.RequireUserId(), userId, token);
            return Ok(new { blocked = true });
        }
        catch (KeyNotFoundException ex) { return NotFound(ex.Message); }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
    }

    [HttpDelete("api/Blocks/{userId:int}"), EnableRateLimiting("writes")]
    public async Task<IActionResult> Unblock(int userId, CancellationToken token) =>
        await blocks.UnblockAsync(User.RequireUserId(), userId, token) ? Ok(new { blocked = false }) : NotFound();
}

/// <summary>Administrator moderation: reports queue, content removal, suspensions and account review.</summary>
[ApiController, Route("api/Moderation"), Authorize(Roles = "Admin")]
public sealed class ModerationController(ModerationService moderation) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken token) => Ok(await moderation.SummaryAsync(token));

    [HttpGet("reports")]
    public async Task<IActionResult> Reports([FromQuery] string? status = ReportStatus.Open, [FromQuery] int skip = 0, [FromQuery] int take = 50, CancellationToken token = default) =>
        Ok(await moderation.ListReportsAsync(status, skip, take, token));

    [HttpPost("reports/{id:int}/resolve"), EnableRateLimiting("writes")]
    public Task<IActionResult> Resolve(int id, ResolveReportDto dto, CancellationToken token) =>
        Run(async () => Ok(await moderation.ResolveReportAsync(User.RequireUserId(), id, dto, token)));

    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] string? q, [FromQuery] string? filter, [FromQuery] int skip = 0, [FromQuery] int take = 50, CancellationToken token = default) =>
        Ok(await moderation.ListUsersAsync(q, filter, skip, take, token));

    [HttpGet("users/{id:int}")]
    public Task<IActionResult> UserDetail(int id, CancellationToken token) =>
        Run(async () => Ok(await moderation.GetUserAsync(User.RequireUserId(), id, token)));

    [HttpPost("users/{id:int}/suspend"), EnableRateLimiting("writes")]
    public Task<IActionResult> Suspend(int id, ModerationNoteDto dto, CancellationToken token) =>
        Run(async () => { await moderation.SuspendAsync(User.RequireUserId(), id, dto.Note, token); return Ok(new { suspended = true }); });

    [HttpPost("users/{id:int}/unsuspend"), EnableRateLimiting("writes")]
    public Task<IActionResult> Unsuspend(int id, ModerationNoteDto dto, CancellationToken token) =>
        Run(async () => { await moderation.UnsuspendAsync(User.RequireUserId(), id, dto.Note, token); return Ok(new { suspended = false }); });

    [HttpPost("posts/{id:int}/{operation:regex(^(hide|restore)$)}"), EnableRateLimiting("writes")]
    public Task<IActionResult> Post(int id, string operation, ModerationNoteDto dto, CancellationToken token) =>
        Run(async () => { await moderation.SetPostHiddenAsync(User.RequireUserId(), id, operation == "hide", dto.Note, token); return Ok(new { hidden = operation == "hide" }); });

    [HttpPost("comments/{id:int}/{operation:regex(^(hide|restore)$)}"), EnableRateLimiting("writes")]
    public Task<IActionResult> Comment(int id, string operation, ModerationNoteDto dto, CancellationToken token) =>
        Run(async () => { await moderation.SetCommentHiddenAsync(User.RequireUserId(), id, operation == "hide", dto.Note, token); return Ok(new { hidden = operation == "hide" }); });

    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] int skip = 0, [FromQuery] int take = 50, CancellationToken token = default) =>
        Ok(await moderation.ListHistoryAsync(skip, take, token));

    private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl = "private, no-store";
        try { return await action(); }
        catch (KeyNotFoundException ex) { return NotFound(ex.Message); }
        catch (InvalidOperationException ex) { return Conflict(ex.Message); }
        catch (ArgumentException ex) { return BadRequest(ex.Message); }
    }
}
