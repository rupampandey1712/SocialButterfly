using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Controllers;

/// <summary>Two-factor authentication: the sign-in step and the member's own settings.</summary>
[Route("api/Account")]
[ApiController]
public sealed class MfaController : ControllerBase
{
    private const string WrongCode = "That code isn't right. Try the newest code from your app, or a recovery code.";

    private readonly MfaService _mfa;
    private readonly MfaChallengeTokens _tokens;
    private readonly IAbuseStore _abuse;
    private readonly BotGate _botGate;
    private readonly IUserService _users;
    private readonly ApplicationDbContext _context;
    private readonly IHostEnvironment _environment;

    public MfaController(MfaService mfa, MfaChallengeTokens tokens, IAbuseStore abuse, BotGate botGate, IUserService users,
        ApplicationDbContext context, IHostEnvironment environment)
    {
        _mfa = mfa;
        _tokens = tokens;
        _abuse = abuse;
        _botGate = botGate;
        _users = users;
        _context = context;
        _environment = environment;
    }

    private bool Secure => AuthCookies.UseSecureCookies(Request, _environment);

    /// <summary>Second sign-in step, after a correct password, one-time code or social sign-in.</summary>
    [AllowAnonymous]
    [EnableRateLimiting("codes")]
    [HttpPost("mfa/verify")]
    public async Task<IActionResult> Verify([FromBody] MfaCodeDto request)
    {
        if (await _botGate.IsHoneypotTrippedAsync(HttpContext, request.Website))
            return StatusCode(StatusCodes.Status401Unauthorized, WrongCode);
        var challenge = _tokens.Read(Request.Cookies[MfaChallengeTokens.CookieName]);
        if (challenge == null)
            return StatusCode(StatusCodes.Status401Unauthorized, new { code = "mfa_expired", message = "This sign-in expired. Please log in again." });

        var accountKey = $"mfa-user:{challenge.UserId}";
        if (await _botGate.CheckAsync(HttpContext, "mfa", accountKey) is { } proofRequired) return proofRequired;
        // A few tries per sign-in; the bot defence above also slows guessing across sign-ins.
        if (await _abuse.IncrementAsync($"mfa-attempts:{challenge.Id}", MfaChallengeTokens.Lifetime) > MfaChallengeTokens.MaxAttempts)
        {
            MfaChallengeTokens.ClearCookie(Response, Secure);
            return StatusCode(StatusCodes.Status401Unauthorized, new { code = "mfa_expired", message = "Too many attempts. Please log in again." });
        }

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == challenge.UserId && !u.IsDeleted);
        // A password change, MFA reset or sign-out-everywhere since the first step voids the challenge.
        if (user == null || user.SessionVersion != challenge.SessionVersion || !user.MfaEnabled)
        {
            MfaChallengeTokens.ClearCookie(Response, Secure);
            return StatusCode(StatusCodes.Status401Unauthorized, new { code = "mfa_expired", message = "This sign-in expired. Please log in again." });
        }

        if (!await _mfa.VerifySecondFactorAsync(user, request.Code))
        {
            await _botGate.Defense.RecordFailureAsync(BotGate.ClientIp(HttpContext), accountKey);
            return StatusCode(StatusCodes.Status401Unauthorized, WrongCode);
        }
        if (!await _abuse.TryClaimAsync($"mfa-challenge:{challenge.Id}", MfaChallengeTokens.Lifetime))
            return StatusCode(StatusCodes.Status401Unauthorized, new { code = "mfa_expired", message = "This sign-in was already completed." });

        await _botGate.Defense.RecordSuccessAsync(BotGate.ClientIp(HttpContext), accountKey);
        MfaChallengeTokens.ClearCookie(Response, Secure);
        try
        {
            var session = SignIn(_users.ToLoginResponse(user, secondFactorVerified: true));
            return Ok(new { session, returnUrl = challenge.ReturnUrl ?? "/" });
        }
        catch (ArgumentException ex) { return StatusCode(StatusCodes.Status401Unauthorized, ex.Message); }
    }

    [Authorize]
    [HttpGet("me/mfa")]
    public Task<MfaStatusDto> Status() => _mfa.GetStatusAsync(User.RequireUserId());

    [Authorize]
    [EnableRateLimiting("writes")]
    [HttpPost("me/mfa/setup")]
    public async Task<ActionResult<MfaSetupDto>> Setup()
    {
        try { return await _mfa.BeginSetupAsync(User.RequireUserId()); }
        catch (InvalidOperationException ex) { return Conflict(ex.Message); }
    }

    [Authorize]
    [EnableRateLimiting("codes")]
    [HttpPost("me/mfa/enable")]
    public async Task<ActionResult<MfaRecoveryCodesDto>> Enable([FromBody] MfaCodeDto request)
    {
        try
        {
            var codes = await _mfa.EnableAsync(User.RequireUserId(), request.Code);
            await ReissueSessionAsync(); // Other devices were signed out; keep this one signed in.
            return new MfaRecoveryCodesDto { RecoveryCodes = codes };
        }
        catch (UnauthorizedAccessException ex) { return BadRequest(ex.Message); }
        catch (InvalidOperationException ex) { return Conflict(ex.Message); }
    }

    [Authorize]
    [EnableRateLimiting("codes")]
    [HttpPost("me/mfa/disable")]
    public async Task<IActionResult> Disable([FromBody] MfaCodeDto request)
    {
        try
        {
            await _mfa.DisableAsync(User.RequireUserId(), request.Code);
            await ReissueSessionAsync();
            return NoContent();
        }
        catch (UnauthorizedAccessException ex) { return BadRequest(ex.Message); }
    }

    [Authorize]
    [EnableRateLimiting("codes")]
    [HttpPost("me/mfa/recovery-codes")]
    public async Task<ActionResult<MfaRecoveryCodesDto>> RegenerateRecoveryCodes([FromBody] MfaCodeDto request)
    {
        try { return new MfaRecoveryCodesDto { RecoveryCodes = await _mfa.RegenerateRecoveryCodesAsync(User.RequireUserId(), request.Code) }; }
        catch (UnauthorizedAccessException ex) { return BadRequest(ex.Message); }
        catch (InvalidOperationException ex) { return Conflict(ex.Message); }
    }

    private async Task ReissueSessionAsync()
    {
        var user = await _users.FindById(User.RequireUserId());
        SignIn(_users.ToLoginResponse(user, secondFactorVerified: true));
    }

    private UserResponseDto SignIn(UserResponseDto session)
    {
        var token = session.Token!;
        var expires = new JwtSecurityTokenHandler().ReadJwtToken(token).ValidTo;
        AuthCookies.SetSession(Response, token, new DateTimeOffset(expires, TimeSpan.Zero), Secure);
        session.Token = null;
        return session;
    }
}
