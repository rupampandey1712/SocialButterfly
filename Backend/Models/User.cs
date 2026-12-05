using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Models
{
    public class User
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        [DisplayFormat(ApplyFormatInEditMode = true, DataFormatString = "{0:dd/MM/yyyy}")]
        public DateTime Dob { get; set; }

        [DataType(DataType.EmailAddress)]
        public string? Email { get; set; }

        [DataType(DataType.Password)]
        [System.Text.Json.Serialization.JsonIgnore]
        public string? PasswordHash { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public int SessionVersion { get; set; }

        [MaxLength(20)] public string? AcceptedPolicyVersion { get; set; }
        public DateTime? TermsAcceptedAt { get; set; }
        public DateTime? PrivacyAcknowledgedAt { get; set; }
        public Guid? GuardianConsentId { get; set; }
        public GuardianConsent? GuardianConsent { get; set; }

        public bool IsDeleted { get; set; } = false;

        public string? Role { get; set; }

        public string? ImagePath { get; set; }

        public string? Information { get;set; }

        /// <summary>Unique handle (lowercase letters, digits, '.' and '_'). Can be used to log in.</summary>
        [MaxLength(30)]
        public string? Username { get; set; }

        /// <summary>E.164 phone number (e.g. +919876543210). Can be used to log in.</summary>
        [MaxLength(20)]
        public string? PhoneNumber { get; set; }

        public bool EmailConfirmed { get; set; }

        // New accounts must prove email ownership. Existing members retain their access.
        public bool EmailConfirmationRequired { get; set; }

        public bool PhoneConfirmed { get; set; }

        /// <summary>"light", "dark" or "system".</summary>
        [MaxLength(10)]
        public string Theme { get; set; } = "system";

        // Notification preferences are stored as opt-outs so every existing user keeps them on.
        public bool MuteLikeNotifications { get; set; }
        public bool MuteCommentNotifications { get; set; }
        public bool MuteFollowNotifications { get; set; }
        public bool MuteNewPostNotifications { get; set; }

        /// <summary>Private accounts show posts, stories and connection lists only to accepted friends.</summary>
        public bool IsPrivate { get; set; }

        /// <summary>Set by a moderator. Suspended accounts cannot sign in and their content is hidden.</summary>
        public DateTime? SuspendedAt { get; set; }
        [MaxLength(500)] public string? SuspensionReason { get; set; }

        /// <summary>Authenticator-app (TOTP) secret, encrypted at rest. Set during setup, used once MFA is enabled.</summary>
        [MaxLength(200)]
        [System.Text.Json.Serialization.JsonIgnore]
        public string? TotpSecretProtected { get; set; }

        /// <summary>Every sign-in method (password, one-time code, reset, social) then also needs a second factor.</summary>
        public bool MfaEnabled { get; set; }
        public DateTime? MfaEnabledAt { get; set; }

        /// <summary>The last accepted TOTP time step, so a code can't be replayed within its 30-second window.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public long? TotpLastUsedStep { get; set; }

        public virtual ICollection<ExternalLogin> ExternalLogins { get; set; } = new List<ExternalLogin>();

        public virtual ICollection<Friend> Senders { get; set; } = new List<Friend>();

        public virtual ICollection<Friend> Receivers { get; set; } = new List<Friend>();



    }
}
