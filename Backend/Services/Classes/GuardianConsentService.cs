using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

public sealed class GuardianConsentService(ApplicationDbContext db, IConfiguration config, IVerificationSender sender)
{
    public bool VerificationEnabled => config.GetValue<bool>("Privacy:GuardianVerificationEnabled") &&
        !string.IsNullOrWhiteSpace(config["Privacy:GuardianVerificationProcedure"]) &&
        !string.IsNullOrWhiteSpace(config["Privacy:BusinessName"]) &&
        !string.IsNullOrWhiteSpace(config["Privacy:PrivacyEmail"]);
    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private string CodeHash(Guid id, string code) => Convert.ToHexString(HMACSHA256.HashData(
        Encoding.UTF8.GetBytes(config["JWT:Secret"] ?? throw new InvalidOperationException("Verification key missing.")),
        Encoding.UTF8.GetBytes($"guardian:{id:N}:{code}")));

    public async Task<Guid> RequestAsync(GuardianRequestDto dto, CancellationToken ct = default)
    {
        if (!dto.AdultGuardianDeclaration || !dto.AcknowledgePrivacy || dto.PolicyVersion != PrivacyRules.PolicyVersion)
            throw new ArgumentException("An adult guardian must acknowledge the privacy notice and start this request.");
        var email = IdentityRules.NormalizeEmail(dto.Email) ?? throw new ArgumentException("Enter a valid guardian email.");
        if (string.IsNullOrWhiteSpace(dto.Name)) throw new ArgumentException("Enter the guardian's name.");
        var item = await db.GuardianConsents.Where(g => g.GuardianEmail == email && g.RevokedAt == null)
            .OrderByDescending(g => g.CreatedAt).FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        if (item != null && item.CodeExpiresAt > now.AddMinutes(9))
            throw new InvalidOperationException("Wait one minute before requesting another code.");
        if (item == null) { item = new GuardianConsent { GuardianEmail = email, GuardianName = dto.Name.Trim(), PolicyVersion = PrivacyRules.PolicyVersion }; db.Add(item); }
        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        item.CodeHash = CodeHash(item.Id, code);
        item.CodeExpiresAt = now.AddMinutes(10);
        item.CodeAttempts = 0;
        await db.SaveChangesAsync(ct);
        try
        {
            await sender.SendAsync(new VerificationCodeMessage(Guid.NewGuid(), VerificationChannels.Email,
                email, "Guardian", code, item.CodeExpiresAt), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { throw new InvalidOperationException("We couldn't send the guardian email. Wait one minute and request another code."); }
        return item.Id;
    }

    public async Task<string> VerifyEmailAsync(GuardianCodeDto dto, CancellationToken ct = default)
    {
        var item = await db.GuardianConsents.SingleOrDefaultAsync(g => g.Id == dto.Id, ct);
        if (item == null || item.CodeExpiresAt <= DateTime.UtcNow || item.CodeAttempts >= 5 || item.RevokedAt != null)
            throw new UnauthorizedAccessException("This code is invalid or expired. Request another email.");
        item.CodeAttempts++;
        var matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(item.CodeHash), Encoding.ASCII.GetBytes(CodeHash(item.Id, dto.Code)));
        if (!matches) { await db.SaveChangesAsync(ct); throw new UnauthorizedAccessException("This code is invalid or expired. Request another email."); }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        item.ManagementTokenHash = HashToken(token);
        item.EmailVerifiedAt = DateTime.UtcNow;
        item.CodeExpiresAt = DateTime.UtcNow; // Single use, including concurrent redemption.
        await db.SaveChangesAsync(ct);
        return token;
    }

    public async Task<GuardianConsent?> FindPrivateAsync(Guid id, string? token, CancellationToken ct = default)
    {
        if (token == null || token.Length != 64) return null;
        var hash = HashToken(token);
        return await db.GuardianConsents.SingleOrDefaultAsync(g => g.Id == id && g.ManagementTokenHash == hash && g.EmailVerifiedAt != null, ct);
    }

    public async Task ApproveAsync(Guid id, int reviewerId, GuardianApprovalDto dto, CancellationToken ct = default)
    {
        if (!VerificationEnabled) throw new InvalidOperationException("Configure the operator's guardian identity/authority verification procedure before approvals can be issued.");
        if (!dto.AdultAndAuthorityVerified || string.IsNullOrWhiteSpace(dto.VerificationReference))
            throw new ArgumentException("Verify adult identity and parental authority using the configured procedure; record an opaque evidence reference, never an identity number.");
        var item = await db.GuardianConsents.SingleOrDefaultAsync(g => g.Id == id && g.EmailVerifiedAt != null && g.RevokedAt == null, ct)
            ?? throw new ArgumentException("This request is unavailable.");
        if (item.AdultAndAuthorityVerifiedAt != null) throw new InvalidOperationException("This request has already been reviewed.");
        item.AdultAndAuthorityVerifiedAt = DateTime.UtcNow;
        item.ReviewedBy = reviewerId;
        item.VerificationReference = dto.VerificationReference.Trim();
        await db.SaveChangesAsync(ct);
    }

    public async Task<string> ConsentAsync(GuardianConsent item, ChildConsentDto dto, CancellationToken ct = default)
    {
        if (!VerificationEnabled || item.AdultAndAuthorityVerifiedAt == null || item.RevokedAt != null)
            throw new InvalidOperationException("Guardian identity and parental authority must be verified first.");
        if (item.UsedAt != null) throw new InvalidOperationException("This permission has already been used for an account.");
        PrivacyRules.ValidateBirthday(dto.Birthday);
        if (PrivacyRules.Age(dto.Birthday) >= 18) throw new ArgumentException("Adults register directly without guardian permission.");
        if (!dto.Consent || dto.PolicyVersion != PrivacyRules.PolicyVersion) throw new ArgumentException("Read the current notice and give explicit guardian consent.");
        var email = IdentityRules.NormalizeEmail(dto.Email) ?? throw new ArgumentException("Enter a valid child account email.");
        if (email == item.GuardianEmail) throw new ArgumentException("Use a separate email for the child's account.");
        var grant = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        item.ChildEmail = email; item.ChildBirthday = dto.Birthday.Date;
        item.ConsentAt = DateTime.UtcNow; item.PolicyVersion = PrivacyRules.PolicyVersion;
        item.GrantHash = HashToken(grant); item.GrantExpiresAt = DateTime.UtcNow.AddDays(7);
        await db.SaveChangesAsync(ct);
        return grant;
    }

    public async Task RevokeAsync(GuardianConsent item, CancellationToken ct = default)
    {
        item.RevokedAt = DateTime.UtcNow;
        item.GrantHash = null;
        var child = await db.Users.SingleOrDefaultAsync(u => u.GuardianConsentId == item.Id, ct);
        if (child != null && PrivacyRules.Age(child.Dob) < 18) child.SessionVersion++;
        await db.SaveChangesAsync(ct);
    }
}
