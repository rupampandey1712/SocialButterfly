using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Tests;

public sealed class TotpTests
{
    // RFC 6238 Appendix B, SHA-1 secret; the 6-digit codes are the last 6 digits of the 8-digit vectors.
    private static readonly byte[] RfcSecret = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    public void Codes_MatchRfc6238(long unixSeconds, string expected) =>
        Assert.Equal(expected, Totp.Code(RfcSecret, Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(unixSeconds))));

    [Fact]
    public void Base32_MatchesTheStandardEncoding() =>
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Base32.Encode(RfcSecret));

    [Fact]
    public void Verify_AllowsOneStepOfDrift_RejectsReplays_AndJunk()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var step = Totp.StepAt(now);
        Assert.Equal(step - 1, Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 1), now, null));
        Assert.Equal(step + 1, Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step + 1), now, null));
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 2), now, null));
        Assert.Equal(step, Totp.Verify(RfcSecret, " " + Totp.Code(RfcSecret, step)[..3] + " " + Totp.Code(RfcSecret, step)[3..], now, null));
        // Once a step is used, it and earlier steps are refused.
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step), now, lastUsedStep: step));
        Assert.Null(Totp.Verify(RfcSecret, Totp.Code(RfcSecret, step - 1), now, lastUsedStep: step));
        Assert.Null(Totp.Verify(RfcSecret, "12345", now, null));
        Assert.Null(Totp.Verify(RfcSecret, null, now, null));
    }

    [Fact]
    public void ProvisioningUri_IsWhatAuthenticatorAppsExpect()
    {
        var uri = Totp.ProvisioningUri(RfcSecret, "SocialButterfly", "ava@example.com");
        Assert.StartsWith("otpauth://totp/SocialButterfly:ava%40example.com?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=SocialButterfly", uri);
        Assert.Contains("digits=6", uri);
        Assert.Contains("period=30", uri);
    }

    [Fact]
    public void SecretProtector_RoundTrips_AndAnotherKeyCannotRead()
    {
        var protector = new MfaSecretProtector(Config(("Security:MfaKey", "first-key-with-plenty-of-length-000000")));
        var other = new MfaSecretProtector(Config(("Security:MfaKey", "other-key-with-plenty-of-length-111111")));
        var sealedSecret = protector.Protect(RfcSecret);

        Assert.Equal(RfcSecret, protector.Unprotect(sealedSecret));
        Assert.Null(other.Unprotect(sealedSecret));
        Assert.Null(protector.Unprotect("not base64!"));
        Assert.DoesNotContain(Base32.Encode(RfcSecret), sealedSecret);
    }

    [Fact]
    public void ChallengeTokens_AreSigned_AndExpire()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var tokens = new MfaChallengeTokens(Config(("JWT:Secret", "challenge-test-secret-with-enough-length")), clock);
        var token = tokens.Issue(42, 3, "/settings");

        var challenge = tokens.Read(token);
        Assert.Equal((42, 3, "/settings"), (challenge!.UserId, challenge.SessionVersion, challenge.ReturnUrl));
        Assert.Null(tokens.Read(token[..^2] + "AA"));
        Assert.Null(new MfaChallengeTokens(Config(("JWT:Secret", "a-different-secret-entirely-1234567890")), clock).Read(token));

        clock.Now += MfaChallengeTokens.Lifetime + TimeSpan.FromSeconds(1);
        Assert.Null(tokens.Read(token));
    }

    internal static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();

    internal sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

public sealed class MfaServiceTests
{
    [Fact]
    public async Task Setup_NeedsAWorkingCode_ThenEveryRecoveryCodeWorksOnce_AndDisableClearsEverything()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.Add(new User { Id = 1, Email = "ava@example.com", Username = "ava" });
        await db.SaveChangesAsync();
        var clock = new TotpTests.MutableClock(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000));
        var protector = new MfaSecretProtector(TotpTests.Config(("JWT:Secret", "mfa-service-test-secret-with-length-123")));
        var mfa = new MfaService(db, protector, new MemoryAbuseStore(new MemoryCache(new MemoryCacheOptions())), clock);

        var setup = await mfa.BeginSetupAsync(1);
        Assert.StartsWith("otpauth://totp/SocialButterfly:ava%40example.com", setup.ProvisioningUri);
        Assert.False((await mfa.GetStatusAsync(1)).Enabled);
        var secret = protector.Unprotect(db.Users.Single().TotpSecretProtected)!;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => mfa.EnableAsync(1, "000000"));
        var versionBefore = db.Users.Single().SessionVersion;
        var codes = await mfa.EnableAsync(1, Totp.Code(secret, Totp.StepAt(clock.Now)));
        Assert.Equal(MfaService.RecoveryCodeCount, codes.Count);
        Assert.Equal(versionBefore + 1, db.Users.Single().SessionVersion); // Other devices signed out.
        Assert.DoesNotContain(db.MfaRecoveryCodes, c => codes.Contains(c.CodeHash)); // Only hashes stored.

        var user = db.Users.Single();
        // The code used to enable can't be reused; the next step's code works once.
        Assert.False(await mfa.VerifySecondFactorAsync(user, Totp.Code(secret, Totp.StepAt(clock.Now))));
        clock.Now += TimeSpan.FromSeconds(30);
        Assert.True(await mfa.VerifySecondFactorAsync(user, Totp.Code(secret, Totp.StepAt(clock.Now))));
        Assert.False(await mfa.VerifySecondFactorAsync(user, Totp.Code(secret, Totp.StepAt(clock.Now))));

        Assert.True(await mfa.VerifySecondFactorAsync(user, codes[0].ToUpperInvariant()));
        Assert.False(await mfa.VerifySecondFactorAsync(user, codes[0]));
        Assert.Equal(MfaService.RecoveryCodeCount - 1, (await mfa.GetStatusAsync(1)).RecoveryCodesRemaining);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => mfa.DisableAsync(1, "123456"));
        await mfa.DisableAsync(1, codes[1]);
        Assert.False(db.Users.Single().MfaEnabled);
        Assert.Null(db.Users.Single().TotpSecretProtected);
        Assert.Empty(db.MfaRecoveryCodes);
    }

    [Fact]
    public async Task SignIn_AsksForTheSecondFactor_OnlyAfterEveryOtherCheckPasses()
    {
        await using var db = TestDbContextFactory.Create();
        var users = SocialTestServices.Users(db);
        var mfaUser = new User { Id = 1, Email = "mfa@example.com", MfaEnabled = true, SessionVersion = 4 };
        var suspended = new User { Id = 2, Email = "s@example.com", MfaEnabled = true, SuspendedAt = DateTime.UtcNow };
        db.Users.AddRange(mfaUser, suspended);
        await db.SaveChangesAsync();

        var required = Assert.Throws<MfaRequiredException>(() => users.ToLoginResponse(mfaUser));
        Assert.Equal((1, 4), (required.UserId, required.SessionVersion));
        Assert.NotNull(users.ToLoginResponse(mfaUser, secondFactorVerified: true).Token);
        // A suspended account learns nothing about its MFA state.
        Assert.Throws<ArgumentException>(() => users.ToLoginResponse(suspended));
    }
}

public sealed class ExternalLoginServiceTests
{
    private static ExternalIdentity Google(string email, bool verified = true, string key = "google-123") =>
        new(ExternalAuth.Google, key, email, verified, "Ava Martin");

    [Fact]
    public async Task VerifiedEmail_JoinsTheExistingAccount_AndTheLinkIsUsedNextTime()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.Add(new User { Id = 1, Email = "ava@example.com", EmailConfirmed = true, EmailConfirmationRequired = true, PasswordHash = "hash" });
        await db.SaveChangesAsync();
        var service = new ExternalLoginService(db);

        var first = await service.SignInAsync(Google("AVA@example.com"));
        Assert.Equal((ExternalOutcomeKind.SignIn, 1), (first.Kind, first.User!.Id));
        Assert.Equal("hash", db.Users.Single().PasswordHash); // A confirmed account keeps its password.

        // Even if the address changes at Google, the stable provider id still finds the account.
        Assert.Equal(1, (await service.SignInAsync(Google("new-address@example.com"))).User!.Id);
        Assert.Single(db.ExternalLogins);
    }

    [Fact]
    public async Task UnverifiedEmail_NeverJoinsAnAccount()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.Add(new User { Id = 1, Email = "ava@example.com", EmailConfirmed = true });
        await db.SaveChangesAsync();
        var service = new ExternalLoginService(db);

        var facebook = await service.SignInAsync(new ExternalIdentity(ExternalAuth.Facebook, "fb-1", "ava@example.com", false, "Ava"));
        Assert.Equal(ExternalOutcomeKind.LinkRequired, facebook.Kind);
        Assert.Empty(db.ExternalLogins);
        Assert.Equal(ExternalOutcomeKind.SignUpRequired, (await service.SignInAsync(Google("someone-new@example.com"))).Kind);
        Assert.Equal(ExternalOutcomeKind.SignUpRequired, (await service.SignInAsync(new ExternalIdentity(ExternalAuth.GitHub, "gh-1", null, false, "x"))).Kind);
    }

    [Fact]
    public async Task PreRegisteredSquatter_LosesTheUnprovenPassword_WhenTheRealOwnerSignsInWithGoogle()
    {
        await using var db = TestDbContextFactory.Create();
        // An attacker registered the victim's address but never confirmed it.
        // They also prepared other ways back in: a GitHub link, their phone, two-factor and a pending login code.
        db.Users.Add(new User
        {
            Id = 1, Email = "victim@example.com", EmailConfirmationRequired = true, EmailConfirmed = false, PasswordHash = "attacker", SessionVersion = 2,
            PhoneNumber = "+14155550100", PhoneConfirmed = true, MfaEnabled = true, MfaEnabledAt = DateTime.UtcNow, TotpSecretProtected = "secret", TotpLastUsedStep = 5
        });
        db.ExternalLogins.Add(new ExternalLogin { UserId = 1, Provider = ExternalAuth.GitHub, ProviderKey = "attacker-gh", Email = "attacker@example.com" });
        db.MfaRecoveryCodes.Add(new MfaRecoveryCode { UserId = 1, CodeHash = "hash" });
        db.VerificationCodes.Add(new VerificationCode { UserId = 1, Target = "+14155550100", Channel = VerificationChannels.Sms, Purpose = VerificationPurposes.Login, CodeHash = "x", CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddMinutes(10) });
        await db.SaveChangesAsync();
        var service = new ExternalLoginService(db);

        var outcome = await service.SignInAsync(Google("victim@example.com"));

        var account = db.Users.Single();
        Assert.Equal(ExternalOutcomeKind.SignIn, outcome.Kind);
        Assert.Null(account.PasswordHash);
        Assert.True(account.EmailConfirmed);
        Assert.Equal(3, account.SessionVersion);
        Assert.Equal(ExternalAuth.Google, Assert.Single(db.ExternalLogins).Provider);
        Assert.Null(account.PhoneNumber);
        Assert.False(account.PhoneConfirmed);
        Assert.False(account.MfaEnabled);
        Assert.Null(account.TotpSecretProtected);
        Assert.Empty(db.MfaRecoveryCodes);
        Assert.All(db.VerificationCodes, c => Assert.NotNull(c.ConsumedAt));
        // The attacker's GitHub identity no longer leads into the account.
        Assert.Equal(ExternalOutcomeKind.SignUpRequired,
            (await service.SignInAsync(new ExternalIdentity(ExternalAuth.GitHub, "attacker-gh", "attacker@example.com", true, "x"))).Kind);
    }

    [Fact]
    public async Task DeletedAccounts_AndForeignLinks_AreRefused_AndTheLastWayInCantBeRemoved()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.AddRange(new User { Id = 1, Email = "a@example.com", EmailConfirmed = true },
            new User { Id = 2, Email = "b@example.com", EmailConfirmed = true },
            new User { Id = 3, IsDeleted = true });
        db.ExternalLogins.AddRange(new ExternalLogin { UserId = 1, Provider = ExternalAuth.Google, ProviderKey = "g-1" },
            new ExternalLogin { UserId = 3, Provider = ExternalAuth.Google, ProviderKey = "g-deleted" });
        await db.SaveChangesAsync();
        var service = new ExternalLoginService(db);

        Assert.Equal(ExternalOutcomeKind.AccountUnavailable, (await service.SignInAsync(Google("x@example.com", key: "g-deleted"))).Kind);
        Assert.Equal(ExternalOutcomeKind.LinkedElsewhere, (await service.LinkAsync(2, Google("b@example.com", key: "g-1"))).Kind);
        Assert.Equal(ExternalOutcomeKind.AlreadyLinked, (await service.LinkAsync(1, Google("a@example.com", key: "g-1"))).Kind);
        Assert.Equal(ExternalOutcomeKind.ProviderAlreadyLinked, (await service.LinkAsync(1, Google("a@example.com", key: "g-2"))).Kind);
        Assert.Equal(ExternalOutcomeKind.Linked, (await service.LinkAsync(2, new ExternalIdentity(ExternalAuth.GitHub, "gh-2", null, false, null))).Kind);

        // Account 1 has no password and only Google: removing it would lock the member out.
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UnlinkAsync(1, "google"));
        db.Users.Single(u => u.Id == 1).PasswordHash = "hash";
        await db.SaveChangesAsync();
        await service.UnlinkAsync(1, "google");
        Assert.DoesNotContain(db.ExternalLogins, l => l.UserId == 1);
    }

    [Fact]
    public async Task SocialSignUp_HasNoPassword_TrustsOnlyVerifiedAddresses_AndKeepsTheAgeRules()
    {
        await using var db = TestDbContextFactory.Create();
        var users = SocialTestServices.Users(db);
        UserRegistrationDto Form(string? email = null, DateTime? dob = null) => new()
        {
            AcceptTerms = true, AcknowledgePrivacy = true, PolicyVersion = PrivacyRules.PolicyVersion, Dob = dob ?? new DateTime(2000, 1, 1),
            Email = email, Username = null, Name = null
        };

        var verified = await users.RegisterExternalAsync(Form(), Google("ava@example.com"));
        var ava = db.Users.Single(u => u.Id == verified.Id);
        Assert.Null(verified.VerificationTarget);
        Assert.True(ava.EmailConfirmed);
        Assert.Null(ava.PasswordHash);
        Assert.Equal("google-123", db.ExternalLogins.Single(l => l.UserId == ava.Id).ProviderKey);

        // A member can't swap in another address as "verified".
        var attempt = await users.RegisterExternalAsync(Form(email: "ceo@example.com"), Google("leo@example.com", key: "google-456"));
        Assert.Equal("leo@example.com", db.Users.Single(u => u.Id == attempt.Id).Email);

        // No address from the provider: the member's own one must be confirmed with a code.
        var github = await users.RegisterExternalAsync(Form(email: "sam@example.com"), new ExternalIdentity(ExternalAuth.GitHub, "gh-9", null, false, "Sam"));
        Assert.Equal("sam@example.com", github.VerificationTarget);
        Assert.False(db.Users.Single(u => u.Id == github.Id).EmailConfirmed);

        await Assert.ThrowsAsync<ArgumentException>(() => users.RegisterExternalAsync(Form(dob: DateTime.UtcNow.Date.AddYears(-15)), Google("kid@example.com", key: "google-kid")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => users.RegisterExternalAsync(Form(), Google("ava@example.com", key: "google-other")));
    }
}

/// <summary>The real pipeline: password → MFA challenge cookie → code → session cookie.</summary>
public sealed class MfaSignInFlowTests
{
    [Fact]
    public async Task PasswordLogin_WithMfa_NeedsTheCode_AndLimitsGuesses()
    {
        await using var host = new MfaHost();
        var secret = host.EnableMfaFor("ava@example.com", "Correct horse 42");

        using var client = host.Client();
        var login = await client.PostAsync("/api/Account/login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["Email"] = "ava@example.com", ["Password"] = "Correct horse 42" }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True((await login.Content.ReadFromJsonAsync<Dictionary<string, object>>())!.ContainsKey("mfaRequired"));
        Assert.DoesNotContain(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith(AuthCookies.SessionCookie + "=") && !c.Contains("expires=Thu, 01 Jan 1970"));
        var challengeCookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith(MfaChallengeTokens.CookieName + "="));
        Assert.Contains("httponly", challengeCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", challengeCookie, StringComparison.OrdinalIgnoreCase);

        var wrong = await client.PostAsJsonAsync("/api/Account/mfa/verify", new { code = "000000" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var right = await client.PostAsJsonAsync("/api/Account/mfa/verify", new { code = Totp.Code(secret, Totp.StepAt(DateTimeOffset.UtcNow)) });
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Contains(right.Headers.GetValues("Set-Cookie"), c => c.StartsWith(AuthCookies.SessionCookie + "="));

        // The same challenge can't complete a second sign-in.
        var again = await client.PostAsJsonAsync("/api/Account/mfa/verify", new { code = Totp.Code(secret, Totp.StepAt(DateTimeOffset.UtcNow) + 1) });
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
    }

    [Fact]
    public async Task GuessingIsCutOffAfterFiveTries_EvenWithTheRightCodeAfterwards()
    {
        await using var host = new MfaHost();
        var secret = host.EnableMfaFor("leo@example.com", "Correct horse 42");
        using var client = host.Client();
        await client.PostAsync("/api/Account/login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["Email"] = "leo@example.com", ["Password"] = "Correct horse 42" }));

        var proofsDemanded = 0;
        for (var i = 0; i < MfaChallengeTokens.MaxAttempts; i++)
        {
            var (response, solvedProof) = await VerifyLikeTheBrowserAsync(client, $"00000{i}");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            if (solvedProof) proofsDemanded++;
        }
        // Layer 1: once failures exceed the free allowance, every further guess costs a proof-of-work.
        Assert.Equal(MfaChallengeTokens.MaxAttempts - (BotDefense.FreeFailuresPerAccount + 1), proofsDemanded);

        // Layer 2: after five tries this sign-in is dead, even with the right code.
        var (late, _) = await VerifyLikeTheBrowserAsync(client, Totp.Code(secret, Totp.StepAt(DateTimeOffset.UtcNow)));
        Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
        Assert.Contains("mfa_expired", await late.Content.ReadAsStringAsync());
    }

    /// <summary>Sends a code; on HTTP 428 solves the proof-of-work and retries once, as the frontend does.</summary>
    private static async Task<(HttpResponseMessage Response, bool SolvedProof)> VerifyLikeTheBrowserAsync(HttpClient client, string code)
    {
        var response = await client.PostAsJsonAsync("/api/Account/mfa/verify", new { code });
        if (response.StatusCode != HttpStatusCode.PreconditionRequired) return (response, false);
        var challenge = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var token = challenge.GetProperty("challenge").GetString()!;
        var difficulty = challenge.GetProperty("difficulty").GetInt32();
        long nonce = 0;
        while (ProofOfWork.LeadingZeroBits(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{token}:{nonce}"))) < difficulty) nonce++;
        using var retry = new HttpRequestMessage(HttpMethod.Post, "/api/Account/mfa/verify") { Content = JsonContent.Create(new { code }) };
        retry.Headers.Add(ProofOfWork.HeaderName, $"{token}:{nonce}");
        return (await client.SendAsync(retry), true);
    }

    [Fact]
    public async Task ConfiguredProviders_AreListed_AndStartARealProviderRedirect_WithoutOpenRedirects()
    {
        await using var host = new MfaHost(withProviders: true);
        using var client = host.Client();

        var providers = await client.GetFromJsonAsync<List<ExternalProviderDto>>("/api/auth/providers");
        Assert.Equal(["Google", "GitHub"], providers!.Select(p => p.Id));

        var start = await client.GetAsync("/api/auth/external/google?returnUrl=https://evil.example/steal");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var location = start.Headers.Location!.ToString();
        Assert.StartsWith("https://accounts.google.com/", location);
        Assert.Contains("redirect_uri=https%3A%2F%2Flocalhost%2Fsignin-google", location);
        Assert.Contains("state=", location);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/auth/external/myspace")).StatusCode);
        var stale = await client.GetAsync("/api/auth/external/complete");
        Assert.Equal("/login?social_error=expired", stale.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/external/google/link")).StatusCode);
    }

    private sealed class MfaHost(bool withProviders = false) : WebApplicationFactory<Program>
    {
        private const string Key = "test-only-mfa-flow-signing-key-at-least-32-characters";
        private readonly DbContextOptions<ApplicationDbContext> _db = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            if (withProviders)
            {
                // Read while the host is being built, so they must be visible that early.
                builder.UseSetting("Authentication:Google:ClientId", "test-google-client");
                builder.UseSetting("Authentication:Google:ClientSecret", "test-google-secret");
                builder.UseSetting("Authentication:GitHub:ClientId", "test-github-client");
                builder.UseSetting("Authentication:GitHub:ClientSecret", "test-github-secret");
            }
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWT:Secret"] = Key, ["JWT:ValidIssuer"] = "mfa-tests", ["JWT:ValidAudience"] = "mfa-tests",
                ["Admin:Email"] = "", ["Database:ApplyMigrations"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ApplicationDbContext>();
                services.AddScoped(_ => new ApplicationDbContext(_db));
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
            });
        }

        /// <summary>A client with a tiny cookie jar plus the CSRF double-submit pair, like a browser.</summary>
        public HttpClient Client()
        {
            var client = new HttpClient(new CookieJar { InnerHandler = Server.CreateHandler() }) { BaseAddress = new Uri("https://localhost") };
            client.DefaultRequestHeaders.Add(CsrfProtectionMiddleware.HeaderName, "test-token");
            return client;
        }

        private sealed class CookieJar : DelegatingHandler
        {
            private readonly Dictionary<string, string> _cookies = new() { [CsrfProtectionMiddleware.CookieName] = "test-token" };

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                request.Headers.Remove("Cookie");
                request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
                var response = await base.SendAsync(request, cancellationToken);
                if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
                {
                    foreach (var header in setCookies)
                    {
                        var pair = header.Split(';')[0];
                        var index = pair.IndexOf('=');
                        var (name, value) = (pair[..index], pair[(index + 1)..]);
                        if (value.Length == 0 || header.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase)) _cookies.Remove(name);
                        else _cookies[name] = value;
                    }
                }
                return response;
            }
        }

        public byte[] EnableMfaFor(string email, string password)
        {
            _ = Services; // Build the host.
            var secret = Totp.NewSecret();
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.Add(new User
            {
                Email = email, Username = email.Split('@')[0], EmailConfirmed = true, Dob = new DateTime(1990, 1, 1), Role = "User",
                PasswordHash = PasswordSecurity.Hash(password), MfaEnabled = true,
                TotpSecretProtected = scope.ServiceProvider.GetRequiredService<MfaSecretProtector>().Protect(secret)
            });
            db.SaveChanges();
            return secret;
        }
    }
}

internal static class SocialTestServices
{
    public static UserService Users(ApplicationDbContext db) => new(db, TotpTests.Config(
            ("JWT:Secret", "social-test-secret-with-enough-length-12"), ("JWT:ValidIssuer", "t"), ("JWT:ValidAudience", "t")),
        new NoBlobs(), new HttpContextAccessor());

    private sealed class NoBlobs : IBlobStorageService
    {
        public Task<string> UploadAsync(IFormFile file, string containerName) => Task.FromResult(file.FileName);
        public Task DeleteAsync(string blobUrl, string containerName) => Task.CompletedTask;
        public string GetBlobUrl(string containerName, string blobName) => blobName;
        public string? ToPublicUrl(string? blobUrl) => blobUrl;
    }
}
