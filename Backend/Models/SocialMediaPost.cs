using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SocialMediaWeb.Models
{
    public class SocialMediaPost
    {
        public int Id { get; set; }
        public string? ImagePath { get; set; }
        [MaxLength(500)] public string? AltText { get; set; }
        public string? Descriprion { get; set; }

        [ForeignKey("User")]
        public int? UserId { get; set; }
        public User? User { get;set; }

        public DateTime? CreatedAt { get; set; }

        /// <summary>Optional soundtrack (blob URL in the "music" container) played with the post.</summary>
        [MaxLength(1000)]
        public string? MusicPath { get; set; }

        [MaxLength(120)]
        public string? MusicTitle { get; set; }

        [MaxLength(120)]
        public string? MusicArtist { get; set; }

        /// <summary>Set when a moderator removes the post. Hidden posts are visible only to administrators.</summary>
        public DateTime? HiddenAt { get; set; }

        public ICollection<Comment> Comments { get; set; } = new List<Comment>();

        public ICollection<Like> Likes { get; set; } = new List<Like>();



    }
}
