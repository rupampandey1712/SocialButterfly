using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Models;

// No child details are accepted until the operator has verified the guardian.
public sealed class GuardianConsent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(80)] public string GuardianName { get; set; } = "";
    [MaxLength(254)] public string GuardianEmail { get; set; } = "";
    [MaxLength(64)] public string CodeHash { get; set; } = "";
    public DateTime CodeExpiresAt { get; set; }
    [ConcurrencyCheck] public int CodeAttempts { get; set; }
    [ConcurrencyCheck] public DateTime? EmailVerifiedAt { get; set; }
    [MaxLength(64)] public string? ManagementTokenHash { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [ConcurrencyCheck] public DateTime? AdultAndAuthorityVerifiedAt { get; set; }
    public int? ReviewedBy { get; set; }
    [MaxLength(200)] public string? VerificationReference { get; set; }
    public DateTime? ConsentAt { get; set; }
    [MaxLength(20)] public string? PolicyVersion { get; set; }
    [MaxLength(254)] public string? ChildEmail { get; set; }
    public DateTime? ChildBirthday { get; set; }
    [MaxLength(64), ConcurrencyCheck] public string? GrantHash { get; set; }
    public DateTime? GrantExpiresAt { get; set; }
    [ConcurrencyCheck] public DateTime? UsedAt { get; set; }
    public int? ChildUserId { get; set; }
    [ConcurrencyCheck] public DateTime? RevokedAt { get; set; }
}
