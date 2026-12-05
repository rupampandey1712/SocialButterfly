using System.ComponentModel.DataAnnotations.Schema;

namespace SocialMediaWeb.Models
{
    public class Comment
    {
        public int Id { get; set; }
        public Guid? AttachmentId { get; set; }
        public MediaAttachment? Attachment { get; set; }
        [System.ComponentModel.DataAnnotations.MaxLength(64)]
        public string? GifId { get; set; }

        public string? Text { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;
        /// <summary>Set when a moderator removes the comment.</summary>
        public DateTime? HiddenAt { get; set; }

        [ForeignKey("User")]
        public int UserId { get;set; }
        public User? User { get; set; }

        [ForeignKey("SocialMediaPost")]
        public int PostId { get; set; }

        public SocialMediaPost? SocialMediaPost { get; set; }
    }
}
