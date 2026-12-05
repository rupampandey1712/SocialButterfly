using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Dtos
{
    /// <summary>A social identity returned by Google, GitHub, Facebook or Apple after sign-in.</summary>
    /// <param name="EmailVerified">True only when the provider asserts it verified the address.</param>
    public sealed record ExternalIdentity(string Provider, string ProviderKey, string? Email, bool EmailVerified, string? Name);

    public sealed class ExternalProviderDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    public sealed class ExternalLinkDto
    {
        public string Provider { get; set; } = string.Empty;
        public string? Email { get; set; }
        public DateTime LinkedAt { get; set; }
    }

    /// <summary>What the sign-up page may show about the pending social identity.</summary>
    public sealed class PendingExternalSignUpDto
    {
        public string Provider { get; set; } = string.Empty;
        public string? Email { get; set; }
        public bool EmailVerified { get; set; }
        public string? Name { get; set; }
    }

    /// <summary>Completes a social sign-up: the profile details a provider doesn't give us.</summary>
    public sealed class ExternalSignUpDto
    {
        public bool AcceptTerms { get; set; }
        public bool AcknowledgePrivacy { get; set; }
        public string? PolicyVersion { get; set; }
        [MaxLength(100)] public string? GuardianGrant { get; set; }
        [MaxLength(100)] public string? Name { get; set; }
        public DateTime Dob { get; set; }
        /// <summary>Only used when the provider gave no email (it is then confirmed with a code).</summary>
        [MaxLength(256)] public string? Email { get; set; }
        [MaxLength(30)] public string? Username { get; set; }
        /// <summary>Honeypot.</summary>
        public string? Website { get; set; }
    }

    public sealed class MfaStatusDto
    {
        public bool Enabled { get; set; }
        public DateTime? EnabledAt { get; set; }
        public int RecoveryCodesRemaining { get; set; }
    }

    public sealed class MfaSetupDto
    {
        /// <summary>Base32 secret for typing into an authenticator app by hand.</summary>
        public string Secret { get; set; } = string.Empty;
        /// <summary>otpauth:// URI the page turns into a QR code.</summary>
        public string ProvisioningUri { get; set; } = string.Empty;
    }

    public sealed class MfaCodeDto
    {
        /// <summary>A 6-digit authenticator code or a recovery code.</summary>
        [MaxLength(32)] public string? Code { get; set; }
        public string? Website { get; set; }
    }

    public sealed class MfaRecoveryCodesDto
    {
        public IReadOnlyList<string> RecoveryCodes { get; set; } = [];
    }
}
