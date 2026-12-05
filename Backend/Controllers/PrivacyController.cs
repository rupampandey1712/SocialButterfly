using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;

namespace SocialMediaWeb.Controllers;

[ApiController, Route("api/privacy")]
public sealed class PrivacyController(ApplicationDbContext db, IConfiguration config, GuardianConsentService guardians,
    AccountPrivacyService accounts, IHostEnvironment environment) : ControllerBase
{
    [AllowAnonymous, HttpGet("config")]
    public async Task<IActionResult> Configuration(CancellationToken ct) => Ok(new
    {
        policyVersion = PrivacyRules.PolicyVersion, jurisdiction = "India", minimumAge = PrivacyRules.MinimumAge,
        businessName = config["Privacy:BusinessName"], businessAddress = config["Privacy:BusinessAddress"],
        supportEmail = config["Privacy:SupportEmail"], privacyEmail = config["Privacy:PrivacyEmail"],
        grievanceOfficer = config["Privacy:GrievanceOfficer"], guardianVerificationEnabled = guardians.VerificationEnabled,
        isMinor = User.GetUserId() is int id && await db.Users.AnyAsync(u => u.Id == id && u.Dob != default && u.Dob > DateTime.UtcNow.Date.AddYears(-18), ct)
    });

    [AllowAnonymous, HttpPost("guardian/request"), EnableRateLimiting("codes")]
    public async Task<IActionResult> RequestGuardian(GuardianRequestDto dto, CancellationToken ct) => await Handle(async () =>
        Ok(new { id = await guardians.RequestAsync(dto, ct), message = "Check your guardian email for a code." }));

    [AllowAnonymous, HttpPost("guardian/verify"), EnableRateLimiting("codes")]
    public async Task<IActionResult> VerifyGuardian(GuardianCodeDto dto, CancellationToken ct) => await Handle(async () =>
        Ok(new { token = await guardians.VerifyEmailAsync(dto, ct) }));

    [AllowAnonymous, HttpGet("guardian/{id:guid}")]
    public async Task<IActionResult> GuardianStatus(Guid id, CancellationToken ct)
    {
        var item = await guardians.FindPrivateAsync(id, Request.Headers["X-Guardian-Token"], ct);
        return item == null ? NotFound() : Ok(new { item.Id, item.GuardianName, emailVerified = item.EmailVerifiedAt != null,
            adultVerified = item.AdultAndAuthorityVerifiedAt != null, consentGiven = item.ConsentAt != null,
            registered = item.UsedAt != null, revoked = item.RevokedAt != null, verificationEnabled = guardians.VerificationEnabled });
    }

    [AllowAnonymous, HttpPost("guardian/{id:guid}/consent"), EnableRateLimiting("codes")]
    public async Task<IActionResult> GiveConsent(Guid id, ChildConsentDto dto, CancellationToken ct) => await Handle(async () =>
    {
        var item = await guardians.FindPrivateAsync(id, Request.Headers["X-Guardian-Token"], ct);
        return item == null ? NotFound() : Ok(new { grant = await guardians.ConsentAsync(item, dto, ct), expiresInDays = 7 });
    });

    [AllowAnonymous, HttpPost("guardian/{id:guid}/revoke"), EnableRateLimiting("codes")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct) => await Handle(async () =>
    {
        var item = await guardians.FindPrivateAsync(id, Request.Headers["X-Guardian-Token"], ct);
        if (item == null) return NotFound();
        await guardians.RevokeAsync(item, ct);
        return Ok(new { revoked = true });
    });

    [Authorize(Roles = "Admin"), HttpGet("guardian/reviews")]
    public async Task<IActionResult> Reviews(CancellationToken ct) => Ok(await db.GuardianConsents.AsNoTracking()
        .Where(g => g.EmailVerifiedAt != null && g.RevokedAt == null && g.AdultAndAuthorityVerifiedAt == null)
        .OrderBy(g => g.CreatedAt).Take(100).Select(g => new { g.Id, g.GuardianName, g.GuardianEmail, g.CreatedAt }).ToListAsync(ct));

    [Authorize(Roles = "Admin"), HttpPost("guardian/{id:guid}/review"), EnableRateLimiting("writes")]
    public async Task<IActionResult> Review(Guid id, GuardianApprovalDto dto, CancellationToken ct) => await Handle(async () =>
    {
        await guardians.ApproveAsync(id, User.RequireUserId(), dto, ct);
        return Ok(new { approved = true });
    });

    [Authorize, HttpPost("me/export"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Export(PrivacyPasswordDto dto, CancellationToken ct) => await Handle(async () =>
        File(JsonSerializer.SerializeToUtf8Bytes(await accounts.ExportAsync(User.RequireUserId(), dto.Password, ct),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)), "application/json", "socialbutterfly-account.json"));

    [Authorize, HttpPost("me/delete"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Delete(PrivacyPasswordDto dto, CancellationToken ct) => await Handle(async () =>
    {
        await accounts.DeleteAsync(User.RequireUserId(), dto, ct);
        AuthCookies.ClearSession(Response, AuthCookies.UseSecureCookies(Request, environment));
        return Ok(new { deleted = true, mediaCleanup = "queued", message = "Account closed. Registration details are retained under restricted access for 180 days, subject to legal holds. Stored-media cleanup is queued. Copies held by recipients, providers and backups follow their retention processes." });
    });

    private async Task<IActionResult> Handle(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl = "private, no-store";
        try { return await action(); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(ex.Message); }
        catch (DbUpdateConcurrencyException) { return Conflict("This request changed. Refresh and try again."); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return BadRequest(ex.Message); }
    }
}
