using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Tests;

public sealed class PrivacyTests
{
    private static IConfiguration Config(bool enabled = true) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["JWT:Secret"] = "privacy-tests-only-very-long-random-separate-secret-value-for-hmac",
        ["Privacy:GuardianVerificationEnabled"] = enabled.ToString(),
        ["Privacy:GuardianVerificationProcedure"] = "Synthetic test identity verification protocol",
        ["Privacy:BusinessName"] = "Synthetic test operator",
        ["Privacy:PrivacyEmail"] = "privacy@example.test"
    }).Build();
    private static UserRegistrationDto Adult() => new() { Email = "adult@example.test", Password = "Test password 123", Dob = new(2000, 1, 1), AcceptTerms = true, AcknowledgePrivacy = true, PolicyVersion = PrivacyRules.PolicyVersion };
    private static UserService Users(ApplicationDbContext db) => new(db, Config(), new Blobs(), new HttpContextAccessor());

    [Fact]
    public async Task Registration_RejectsMissingAcceptance_StaleVersion_AndUnderageBeforeCreatingData()
    {
        await using var db = TestDbContextFactory.Create();
        var users = Users(db);
        var dto = Adult(); dto.AcceptTerms = false;
        await Assert.ThrowsAsync<ArgumentException>(() => users.RegisterAsync(dto));
        dto.AcceptTerms = true; dto.PolicyVersion = "old";
        await Assert.ThrowsAsync<ArgumentException>(() => users.RegisterAsync(dto));
        dto.PolicyVersion = PrivacyRules.PolicyVersion; dto.Dob = DateTime.UtcNow.AddYears(-12);
        await Assert.ThrowsAsync<ArgumentException>(() => users.RegisterAsync(dto));
        dto.Dob = DateTime.UtcNow.AddYears(-15);
        await Assert.ThrowsAsync<ArgumentException>(() => users.RegisterAsync(dto));
        Assert.Empty(db.Users);
    }

    [Fact]
    public async Task GuardianFlow_RequiresVerifiedAdultBeforeChildData_BindsGrant_ConsumesOnce_AndWithdrawsAccess()
    {
        await using var db = TestDbContextFactory.Create();
        var sender = new Sender(); var guardians = new GuardianConsentService(db, Config(), sender);
        var id = await guardians.RequestAsync(new() { Name = "Test Guardian", Email = "guardian@example.test", AdultGuardianDeclaration = true, AcknowledgePrivacy = true, PolicyVersion = PrivacyRules.PolicyVersion });
        Assert.Null(db.GuardianConsents.Single().ChildEmail);
        var token = await guardians.VerifyEmailAsync(new() { Id = id, Code = sender.Message!.Code });
        Assert.Null(await guardians.FindPrivateAsync(id, new string('f', 64)));
        var item = (await guardians.FindPrivateAsync(id, token))!;
        var consent = new ChildConsentDto { Email = "child@example.test", Birthday = DateTime.UtcNow.Date.AddYears(-15), Consent = true, PolicyVersion = PrivacyRules.PolicyVersion };
        await Assert.ThrowsAsync<InvalidOperationException>(() => guardians.ConsentAsync(item, consent));
        Assert.Null(item.ChildEmail);
        await Assert.ThrowsAsync<ArgumentException>(() => guardians.ApproveAsync(id, 99, new() { AdultAndAuthorityVerified = false, VerificationReference = "test-only-ref" }));
        await guardians.ApproveAsync(id, 99, new() { AdultAndAuthorityVerified = true, VerificationReference = "synthetic-identity-ref" });
        var grant = await guardians.ConsentAsync(item, consent);
        var dto = Adult(); dto.Dob = consent.Birthday; dto.GuardianGrant = grant;
        await Assert.ThrowsAsync<ArgumentException>(() => Users(db).RegisterAsync(dto)); // Email binding.
        dto.Email = consent.Email;
        var result = await Users(db).RegisterWithResultAsync(dto);
        var child = await db.Users.SingleAsync(); child.EmailConfirmed = true; await db.SaveChangesAsync();
        Assert.Equal(id, child.GuardianConsentId); Assert.NotNull(item.UsedAt);
        Assert.Equal(PrivacyRules.PolicyVersion, child.AcceptedPolicyVersion);
        Assert.NotNull(child.PrivacyAcknowledgedAt);
        Assert.Equal(result.Id, Users(db).ToLoginResponse(child).Id);
        await Assert.ThrowsAsync<ArgumentException>(() => Users(db).RegisterAsync(dto));
        await guardians.RevokeAsync(item);
        Assert.Equal(1, child.SessionVersion);
        Assert.Throws<ArgumentException>(() => Users(db).ToLoginResponse(child));
    }

    [Fact]
    public async Task GuardianEmailCodes_AreHashed_Expiring_AttemptLimited_AndNeverSufficientForApproval()
    {
        await using var db = TestDbContextFactory.Create();
        var sender = new Sender(); var guardians = new GuardianConsentService(db, Config(false), sender);
        var id = await guardians.RequestAsync(new() { Name = "Guardian", Email = "parent@example.test", AdultGuardianDeclaration = true, AcknowledgePrivacy = true, PolicyVersion = PrivacyRules.PolicyVersion });
        Assert.DoesNotContain(sender.Message!.Code, db.GuardianConsents.Single().CodeHash);
        for (var i = 0; i < 5; i++) await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guardians.VerifyEmailAsync(new() { Id = id, Code = "000000" }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => guardians.VerifyEmailAsync(new() { Id = id, Code = sender.Message!.Code }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => guardians.ApproveAsync(id, 99, new() { AdultAndAuthorityVerified = true, VerificationReference = "test" }));
    }

    [Fact]
    public async Task AccountErasure_Reauthenticates_RemovesContent_RevokesSessions_AndQueuesMediaDurably()
    {
        await using var db = TestDbContextFactory.Create();
        var user = new User { Id = 1, Email = "erase@example.test", Username = "erase", Name = "Erase", Dob = new(2000, 1, 1), PasswordHash = PasswordSecurity.Hash("Test password 123"), ImagePath = "/api/PublicMedia/profile-images/test.png" };
        db.Users.AddRange(user, new User { Id = 2, Name = "Other" });
        db.Posts.Add(new() { Id = 1, UserId = 1, Descriprion = "private synthetic text", ImagePath = "/api/PublicMedia/post-images/test.jpg" });
        db.ChatMessages.Add(new() { SenderId = 1, ReceiverId = 2, Content = "Synthetic message" });
        db.Comments.Add(new() { UserId = 2, PostId = 1, Text = "Synthetic reply" });
        db.Follows.Add(new() { FollowerId = 2, FollowingId = 1 });
        db.VerificationCodes.Add(new() { UserId = 1, Target = "erase@example.test", Channel = "Email", Purpose = "Verify", CodeHash = "test" });
        await db.SaveChangesAsync();
        var revision = db.RagCorpusStates.Single().Version;
        var service = new AccountPrivacyService(db);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.DeleteAsync(1, new() { Password = "wrong", Confirmation = "DELETE" }));
        await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteAsync(1, new() { Password = "Test password 123", Confirmation = "" }));
        Assert.Single(db.Posts);
        var export = JsonSerializer.Serialize(await service.ExportAsync(1, "Test password 123"));
        Assert.DoesNotContain("PasswordHash", export); Assert.DoesNotContain("CodeHash", export);
        await service.DeleteAsync(1, new() { Password = "Test password 123", Confirmation = "DELETE" });
        var retained = Assert.Single(db.RetainedRecords.Where(r => r.Kind == "Registration"));
        Assert.Contains("erase@example.test", retained.Payload);
        Assert.DoesNotContain("PasswordHash", retained.Payload);
        Assert.InRange(retained.ExpiresAt!.Value, DateTime.UtcNow.AddDays(180).AddMinutes(-1), DateTime.UtcNow.AddDays(180));
        Assert.True(user.IsDeleted); Assert.Null(user.PasswordHash); Assert.Null(user.Email); Assert.Null(user.Username); Assert.Equal(1, user.SessionVersion);
        Assert.Empty(db.Posts); Assert.Empty(db.Comments); Assert.Empty(db.ChatMessages); Assert.Empty(db.Follows); Assert.Empty(db.VerificationCodes);
        Assert.Equal(2, db.MediaErasures.Count()); Assert.True(db.RagCorpusStates.Single().Version > revision);
        Assert.Equal("Other", (await db.Users.FindAsync(2))!.Name);
    }

    [Fact]
    public async Task PrivacyRoutes_EnforceAdminAndAccountBoundaries_AndMinorAiLocks()
    {
        await using var host = new AgentApiTests.AgentHost();
        using var anonymous = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/privacy/config")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/privacy/guardian/reviews")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.GetAsync("/guardian-reviews")).StatusCode);
        using var member = host.AuthenticatedClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/privacy/guardian/reviews")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/guardian-reviews")).StatusCode);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var guardian = new GuardianConsent { ConsentAt = DateTime.UtcNow, AdultAndAuthorityVerifiedAt = DateTime.UtcNow };
            db.GuardianConsents.Add(guardian); var user = db.Users.Single(); user.Dob = DateTime.UtcNow.AddYears(-15); user.GuardianConsentId = guardian.Id; await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/GenAi/workflows")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/Gifs/config")).StatusCode);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(); db.GuardianConsents.Single().RevokedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync("/api/Account/me/settings")).StatusCode);
    }

    private sealed class Sender : IVerificationSender
    {
        public VerificationCodeMessage? Message;
        public Task SendAsync(VerificationCodeMessage message, CancellationToken ct = default) { Message = message; return Task.CompletedTask; }
    }
    private sealed class Blobs : IBlobStorageService
    {
        public Task<string> UploadAsync(IFormFile f, string c) => Task.FromResult("/test");
        public Task DeleteAsync(string u, string c) => Task.CompletedTask;
        public string GetBlobUrl(string c, string n) => $"/{c}/{n}";
        public string? ToPublicUrl(string? u) => u;
    }
}
