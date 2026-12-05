using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Dtos
{
    public class UserRegistrationDto
    {
        public bool AcceptTerms { get; set; }
        public bool AcknowledgePrivacy { get; set; }
        public string? PolicyVersion { get; set; }
        [MaxLength(100)] public string? GuardianGrant { get; set; }
        public string? Name { get; set; }

        [DisplayFormat(ApplyFormatInEditMode = true, DataFormatString = "{0:dd/MM/yyyy}")]
        public DateTime Dob { get; set; }

        [DataType(DataType.EmailAddress)]
        public string? Email { get; set; }

        [DataType(DataType.Password)]
        public string? Password { get; set; }

        public string? Role { get; set; }

        public bool IsDeleted { get; set; } = false;

        public IFormFile? ImageFile { get; set; }

        public string? Image { get; set; }

        public string? Information { get; set; }

        public string? Username { get; set; }

        public string? PhoneNumber { get; set; }

        /// <summary>Honeypot: hidden from people, so only bots fill it in.</summary>
        public string? Website { get; set; }


    }
}
