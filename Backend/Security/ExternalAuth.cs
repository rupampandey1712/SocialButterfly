using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OAuth;
using SocialMediaWeb.Dtos;

namespace SocialMediaWeb.Security
{
    /// <summary>
    /// "Continue with Google / GitHub / Facebook / Apple". Each provider is enabled only when its
    /// credentials are configured (Authentication:{Provider}:...). The provider's result lands in a
    /// short-lived, HttpOnly "external" cookie; the app then signs in, links or finishes sign-up and
    /// issues its normal session cookie. No provider tokens are kept.
    /// </summary>
    public static class ExternalAuth
    {
        public const string Scheme = "External";
        public const string ProviderItem = "sb_provider";
        public const string LinkUserItem = "sb_link_user";
        public const string ReturnUrlItem = "sb_return";
        public const string EmailVerifiedClaim = "sb_email_verified";

        public const string Google = "Google";
        public const string GitHub = "GitHub";
        public const string Facebook = "Facebook";
        public const string Apple = "Apple";

        public static AuthenticationBuilder AddExternalLogins(this AuthenticationBuilder builder, IConfiguration configuration)
        {
            var enabled = new List<ExternalProviderDto>();
            builder.AddCookie(Scheme, options =>
            {
                options.Cookie.Name = "sb_external";
                options.Cookie.HttpOnly = true;
                // Lax: it must survive the top-level redirect back from the provider.
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.Path = "/api/auth/external";
                options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            });

            var google = configuration.GetSection("Authentication:Google");
            if (Configured(google["ClientId"], google["ClientSecret"]))
            {
                builder.AddGoogle(Google, options =>
                {
                    options.ClientId = google["ClientId"]!;
                    options.ClientSecret = google["ClientSecret"]!;
                    options.CallbackPath = "/signin-google";
                    Common(options);
                    // Google's userinfo reports whether it verified the address (v3 and v2 names).
                    options.ClaimActions.MapJsonKey(EmailVerifiedClaim, "email_verified");
                    options.ClaimActions.MapJsonKey(EmailVerifiedClaim, "verified_email");
                });
                enabled.Add(new() { Id = Google, Name = "Google" });
            }

            var github = configuration.GetSection("Authentication:GitHub");
            if (Configured(github["ClientId"], github["ClientSecret"]))
            {
                builder.AddGitHub(GitHub, options =>
                {
                    options.ClientId = github["ClientId"]!;
                    options.ClientSecret = github["ClientSecret"]!;
                    options.CallbackPath = "/signin-github";
                    options.Scope.Add("user:email");
                    Common(options);
                    // The profile email may be unverified or hidden: use the verified primary address.
                    options.Events.OnCreatingTicket = UseGitHubVerifiedEmailAsync;
                });
                enabled.Add(new() { Id = GitHub, Name = "GitHub" });
            }

            var facebook = configuration.GetSection("Authentication:Facebook");
            if (Configured(facebook["AppId"], facebook["AppSecret"]))
            {
                builder.AddFacebook(Facebook, options =>
                {
                    options.AppId = facebook["AppId"]!;
                    options.AppSecret = facebook["AppSecret"]!;
                    options.CallbackPath = "/signin-facebook";
                    Common(options);
                    // Facebook doesn't say whether an address is verified, so it never joins accounts by email.
                });
                enabled.Add(new() { Id = Facebook, Name = "Facebook" });
            }

            var apple = configuration.GetSection("Authentication:Apple");
            if (Configured(apple["ClientId"], apple["TeamId"]) && Configured(apple["KeyId"], apple["PrivateKey"]))
            {
                var privateKey = apple["PrivateKey"]!.Replace("\\n", "\n");
                builder.AddApple(Apple, options =>
                {
                    options.ClientId = apple["ClientId"]!; // The Services ID, e.g. com.example.web
                    options.TeamId = apple["TeamId"]!;
                    options.KeyId = apple["KeyId"]!;
                    options.GenerateClientSecret = true;
                    options.PrivateKey = (_, _) => Task.FromResult(privateKey.AsMemory());
                    options.CallbackPath = "/signin-apple";
                    options.Scope.Add("email");
                    options.Scope.Add("name");
                    Common(options);
                    options.Events.OnCreatingTicket = UseAppleEmailVerified;
                });
                enabled.Add(new() { Id = Apple, Name = "Apple" });
            }

            builder.Services.AddSingleton(new ExternalProviders(enabled));
            return builder;
        }

        private static bool Configured(string? first, string? second) => !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second);

        private static void Common(RemoteAuthenticationOptions options)
        {
            options.SignInScheme = Scheme;
            options.SaveTokens = false;
            options.Events.OnRemoteFailure = context =>
            {
                // Cancelled at the provider, or a stale/forged callback: never show the error page.
                var linking = context.Properties?.Items.ContainsKey(LinkUserItem) == true;
                context.Response.Redirect(linking ? "/settings?tab=signin&link_error=cancelled" : "/login?social_error=cancelled");
                context.HandleResponse();
                return Task.CompletedTask;
            };
        }

        private static async Task UseGitHubVerifiedEmailAsync(OAuthCreatingTicketContext context)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user/emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.UserAgent.ParseAdd("SocialButterfly");
            using var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted);
            if (!response.IsSuccessStatusCode) return;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(context.HttpContext.RequestAborted));
            var primary = json.RootElement.EnumerateArray().FirstOrDefault(e =>
                e.TryGetProperty("primary", out var p) && p.GetBoolean() && e.TryGetProperty("verified", out var v) && v.GetBoolean());
            if (primary.ValueKind != JsonValueKind.Object || primary.GetProperty("email").GetString() is not { Length: > 0 } email) return;
            foreach (var claim in context.Identity!.FindAll(ClaimTypes.Email).ToArray()) context.Identity.RemoveClaim(claim);
            context.Identity.AddClaim(new Claim(ClaimTypes.Email, email));
            context.Identity.AddClaim(new Claim(EmailVerifiedClaim, "true"));
        }

        private static Task UseAppleEmailVerified(OAuthCreatingTicketContext context)
        {
            // The handler has already validated Apple's id_token; read its email_verified claim.
            if (context.TokenResponse.Response?.RootElement.TryGetProperty("id_token", out var idToken) == true &&
                idToken.GetString() is { } jwt)
            {
                var token = new JwtSecurityTokenHandler().ReadJwtToken(jwt);
                var verified = token.Claims.FirstOrDefault(c => c.Type == "email_verified")?.Value;
                if (verified != null) context.Identity!.AddClaim(new Claim(EmailVerifiedClaim, verified));
                if (context.Identity!.FindFirst(ClaimTypes.Email) == null && token.Claims.FirstOrDefault(c => c.Type == "email")?.Value is { } email)
                    context.Identity.AddClaim(new Claim(ClaimTypes.Email, email));
            }
            return Task.CompletedTask;
        }

        /// <summary>Normalises a provider result. Null if the provider sent no stable user id.</summary>
        public static ExternalIdentity? ToIdentity(string provider, ClaimsPrincipal principal)
        {
            var key = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(key) || key.Length > 256) return null;
            var email = principal.FindFirstValue(ClaimTypes.Email);
            var verified = string.Equals(principal.FindFirstValue(EmailVerifiedClaim), "true", StringComparison.OrdinalIgnoreCase);
            var name = principal.FindFirstValue(ClaimTypes.Name)
                ?? string.Join(' ', new[] { principal.FindFirstValue(ClaimTypes.GivenName), principal.FindFirstValue(ClaimTypes.Surname) }.Where(p => !string.IsNullOrWhiteSpace(p)));
            return new ExternalIdentity(provider, key, string.IsNullOrWhiteSpace(email) ? null : email.Trim(), verified && !string.IsNullOrWhiteSpace(email),
                string.IsNullOrWhiteSpace(name) ? null : name.Trim()[..Math.Min(name.Trim().Length, 100)]);
        }
    }

    /// <summary>Providers with credentials configured, for the "Continue with ..." buttons.</summary>
    public sealed class ExternalProviders(IReadOnlyList<ExternalProviderDto> enabled)
    {
        public IReadOnlyList<ExternalProviderDto> Enabled { get; } = enabled;

        public string? Canonical(string? provider) =>
            Enabled.FirstOrDefault(p => string.Equals(p.Id, provider, StringComparison.OrdinalIgnoreCase))?.Id;
    }
}
