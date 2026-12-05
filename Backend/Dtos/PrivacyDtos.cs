using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Dtos;

public sealed class GuardianRequestDto
{
    [Required, MaxLength(80)] public string Name { get; set; } = "";
    [Required, EmailAddress, MaxLength(254)] public string Email { get; set; } = "";
    public bool AdultGuardianDeclaration { get; set; }
    public bool AcknowledgePrivacy { get; set; }
    public string? PolicyVersion { get; set; }
}
public sealed class GuardianCodeDto
{
    public Guid Id { get; set; }
    [Required, RegularExpression("^[0-9]{6}$")] public string Code { get; set; } = "";
}
public sealed class GuardianApprovalDto
{
    public bool AdultAndAuthorityVerified { get; set; }
    [Required, MaxLength(200)] public string VerificationReference { get; set; } = "";
}
public sealed class ChildConsentDto
{
    [Required, EmailAddress, MaxLength(254)] public string Email { get; set; } = "";
    public DateTime Birthday { get; set; }
    public bool Consent { get; set; }
    public string? PolicyVersion { get; set; }
}
public sealed class PrivacyPasswordDto
{
    [Required, MaxLength(200)] public string Password { get; set; } = "";
    public string? Confirmation { get; set; }
}
