using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Models
{
    /// <summary>A social identity (Google, GitHub, Facebook, Apple) linked to a member account.</summary>
    public class ExternalLogin
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public User? User { get; set; }

        /// <summary>The authentication scheme name, e.g. "Google".</summary>
        [MaxLength(32)] public string Provider { get; set; } = string.Empty;

        /// <summary>The provider's stable, unique user id (never the email, which can change).</summary>
        [MaxLength(256)] public string ProviderKey { get; set; } = string.Empty;

        /// <summary>Shown in Settings so members can tell linked accounts apart.</summary>
        [MaxLength(256)] public string? Email { get; set; }

        public DateTime LinkedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>One-time MFA recovery code. Only a SHA-256 hash is stored.</summary>
    public class MfaRecoveryCode
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        [MaxLength(64)] public string CodeHash { get; set; } = string.Empty;
        public DateTime? UsedAt { get; set; }
    }
}
