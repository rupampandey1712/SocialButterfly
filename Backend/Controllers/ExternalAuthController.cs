using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Controllers;

/// <summary>
/// Social sign-in. The browser navigates (not XHR) to <c>/api/auth/external/{provider}</c>, signs in at
/// the provider, and comes back to <c>/api/auth/external/complete</c>, which redirects to the app.
/// </summary>
[Route("api/auth")]
[ApiController]
public sealed class ExternalAuthController : ControllerBase
{
    private readonly ExternalProviders _providers;
    private readonly ExternalLoginService _externalLogins;
    private readonly IUserService _users;
    private readonly IVerificationService _verification;
    private readonly MfaChallengeTokens _mfaTokens;
    private readonly BotGate _botGate;
    private readonly ApplicationDbContext _context;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<ExternalAuthController> _logger;

    public ExternalAuthController(ExternalProviders providers, ExternalLoginService externalLogins, IUserService users,
        IVerificationService verification, MfaChallengeTokens mfaTokens, BotGate botGate, ApplicationDbContext context,
        IHostEnvironment environment, ILogger<ExternalAuthController> logger)
    {
        _providers = providers;
        _externalLogins = externalLogins;
        _users = users;
        _verification = verification;
        _mfaTokens = mfaTokens;
        _botGate = botGate;
        _context = context;
        _environment = environment;
        _logger = logger;
    }

    private bool Secure => AuthCookies.UseSecureCookies(Request, _environment);

    /// <summary>Which "Continue with ..." buttons to show.</summary>
    [AllowAnonymous]
    [HttpGet("providers")]
    public IReadOnlyList<ExternalProviderDto> Providers() => _providers.Enabled;

    /// <summary>Starts sign-in (or sign-up) with a provider.</summary>
    [AllowAnonymous]
    [HttpGet("external/{provider}")]
    public IActionResult Start(string provider, [FromQuery] string? returnUrl)
    {
        var scheme = _providers.Canonical(provider);
        if (scheme == null) return NotFound();
        return Challenge(Properties(scheme, LocalOnly(returnUrl), linkUserId: null), scheme);
    }

    /// <summary>Connects a provider to the signed-in account (Settings).</summary>
    [Authorize]
    [HttpGet("external/{provider}/link")]
    public IActionResult StartLink(string provider)
    {
        var scheme = _providers.Canonical(provider);
        if (scheme == null) return NotFound();
        // The account id travels inside the provider round trip's protected state, because the
        // SameSite=Strict session cookie isn't sent when the provider redirects back.
        return Challenge(Properties(scheme, "/settings", User.RequireUserId()), scheme);
    }

    [AllowAnonymous]
    [HttpGet("external/complete")]
    public async Task<IActionResult> Complete()
    {
        var result = await HttpContext.AuthenticateAsync(ExternalAuth.Scheme);
        if (!result.Succeeded || result.Properties?.Items.TryGetValue(ExternalAuth.ProviderItem, out var provider) != true || provider == null)
            return Redirect("/login?social_error=expired");
        var identity = ExternalAuth.ToIdentity(provider, result.Principal!);
        if (identity == null)
        {
            await HttpContext.SignOutAsync(ExternalAuth.Scheme);
            return Redirect("/login?social_error=failed");
        }
        var returnUrl = LocalOnly(result.Properties.Items.TryGetValue(ExternalAuth.ReturnUrlItem, out var requested) ? requested : null);

        if (result.Properties.Items.TryGetValue(ExternalAuth.LinkUserItem, out var linkUser) && int.TryParse(linkUser, out var linkUserId))
        {
            await HttpContext.SignOutAsync(ExternalAuth.Scheme);
            var linked = await _externalLogins.LinkAsync(linkUserId, identity);
            return Redirect(linked.Kind is ExternalOutcomeKind.Linked or ExternalOutcomeKind.AlreadyLinked
                ? $"/settings?tab=signin&linked={Uri.EscapeDataString(provider)}"
                : $"/settings?tab=signin&link_error={Code(linked.Kind)}&provider={Uri.EscapeDataString(provider)}");
        }

        var outcome = await _externalLogins.SignInAsync(identity);
        if (outcome.Kind == ExternalOutcomeKind.SignUpRequired)
        {
            // Keep the external cookie: the sign-up page reads it to finish the account.
            return Redirect("/register?social=1");
        }

        await HttpContext.SignOutAsync(ExternalAuth.Scheme);
        if (outcome.Kind != ExternalOutcomeKind.SignIn || outcome.User == null)
            return Redirect($"/login?social_error={Code(outcome.Kind)}&provider={Uri.EscapeDataString(provider)}");
        return IssueSessionOrMfa(outcome.User, returnUrl);
    }

    /// <summary>The pending social identity, for prefilling the sign-up form.</summary>
    [AllowAnonymous]
    [HttpGet("external/pending")]
    public async Task<ActionResult<PendingExternalSignUpDto>> Pending()
    {
        var identity = await PendingIdentityAsync();
        if (identity == null) return NotFound();
        return new PendingExternalSignUpDto { Provider = identity.Provider, Email = identity.Email, EmailVerified = identity.EmailVerified, Name = identity.Name };
    }

    /// <summary>Finishes sign-up with the pending social identity.</summary>
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("external/register")]
    public async Task<IActionResult> Register([FromBody] ExternalSignUpDto request)
    {
        if (await _botGate.IsHoneypotTrippedAsync(HttpContext, request.Website))
            return BadRequest("We couldn't create your account. Please try again.");
        if (await _botGate.CheckAsync(HttpContext, "register", null) is { } challenge)
            return challenge;
        var identity = await PendingIdentityAsync();
        if (identity == null) return BadRequest("Your sign-in with the provider expired. Please start again.");

        try
        {
            var result = await _users.RegisterExternalAsync(new UserRegistrationDto
            {
                AcceptTerms = request.AcceptTerms, AcknowledgePrivacy = request.AcknowledgePrivacy, PolicyVersion = request.PolicyVersion,
                GuardianGrant = request.GuardianGrant, Name = string.IsNullOrWhiteSpace(request.Name) ? identity.Name : request.Name,
                Dob = request.Dob, Email = request.Email, Username = request.Username
            }, identity);
            await HttpContext.SignOutAsync(ExternalAuth.Scheme);

            if (result.VerificationTarget != null)
            {
                // The provider didn't verify (or give) an address: confirm it with a code, as for any sign-up.
                try { result.Verification = await _verification.SendCodeAsync(new SendCodeRequestDto { Target = result.VerificationTarget, Purpose = VerificationPurposes.Verify }); }
                catch (InvalidOperationException) { result.VerificationError = "Your account was created, but we couldn't send the email. Please request another code."; }
                return Ok(result);
            }

            var user = await _users.FindById(result.Id);
            return Ok(new { signedIn = true, session = SignIn(_users.ToLoginResponse(user)) });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(ex.Message);
        }
    }

    [Authorize]
    [HttpGet("external/links")]
    public Task<IReadOnlyList<ExternalLinkDto>> Links() => _externalLogins.ListAsync(User.RequireUserId());

    [Authorize]
    [EnableRateLimiting("writes")]
    [HttpDelete("external/{provider}")]
    public async Task<IActionResult> Unlink(string provider)
    {
        try
        {
            await _externalLogins.UnlinkAsync(User.RequireUserId(), provider);
            return NoContent();
        }
        catch (KeyNotFoundException ex) { return NotFound(ex.Message); }
        catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
    }

    private IActionResult IssueSessionOrMfa(User user, string returnUrl)
    {
        try
        {
            SignIn(_users.ToLoginResponse(user));
            return Redirect(returnUrl);
        }
        catch (MfaRequiredException mfa)
        {
            MfaChallengeTokens.SetCookie(Response, _mfaTokens.Issue(mfa.UserId, mfa.SessionVersion, returnUrl), Secure);
            return Redirect("/login?mfa=1");
        }
        catch (EmailConfirmationRequiredException) { return Redirect("/login?social_error=confirm_email"); }
        catch (ArgumentException ex)
        {
            _logger.LogInformation("Social sign-in refused for user {UserId}: {Reason}", user.Id, ex.Message);
            return Redirect("/login?social_error=unavailable");
        }
    }

    private UserResponseDto SignIn(UserResponseDto session)
    {
        var token = session.Token!;
        var expires = new JwtSecurityTokenHandler().ReadJwtToken(token).ValidTo;
        AuthCookies.SetSession(Response, token, new DateTimeOffset(expires, TimeSpan.Zero), Secure);
        session.Token = null;
        return session;
    }

    private async Task<ExternalIdentity?> PendingIdentityAsync()
    {
        var result = await HttpContext.AuthenticateAsync(ExternalAuth.Scheme);
        if (!result.Succeeded || result.Properties?.Items.TryGetValue(ExternalAuth.ProviderItem, out var provider) != true || provider == null ||
            result.Properties.Items.ContainsKey(ExternalAuth.LinkUserItem))
            return null;
        return ExternalAuth.ToIdentity(provider, result.Principal!);
    }

    private static AuthenticationProperties Properties(string scheme, string returnUrl, int? linkUserId)
    {
        var properties = new AuthenticationProperties { RedirectUri = "/api/auth/external/complete" };
        properties.Items[ExternalAuth.ProviderItem] = scheme;
        properties.Items[ExternalAuth.ReturnUrlItem] = returnUrl;
        if (linkUserId != null) properties.Items[ExternalAuth.LinkUserItem] = linkUserId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return properties;
    }

    /// <summary>Only same-site paths: never an open redirect to another site.</summary>
    private string LocalOnly(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && !returnUrl.StartsWith("/api", StringComparison.OrdinalIgnoreCase) ? returnUrl : "/";

    private static string Code(ExternalOutcomeKind kind) => kind switch
    {
        ExternalOutcomeKind.LinkRequired => "link_required",
        ExternalOutcomeKind.LinkedElsewhere => "linked_elsewhere",
        ExternalOutcomeKind.ProviderAlreadyLinked => "provider_already_linked",
        ExternalOutcomeKind.AccountUnavailable => "unavailable",
        _ => "failed"
    };
}
