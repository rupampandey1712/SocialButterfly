using SocialMediaWeb.Models;
using System.ComponentModel.DataAnnotations.Schema;

namespace SocialMediaWeb.Dtos
{
    public class CreateCommentDto
    {
        public Guid? AttachmentId { get; set; }
        [System.ComponentModel.DataAnnotations.RegularExpression("^[A-Za-z0-9]{1,64}$", ErrorMessage = "Choose a valid GIPHY GIF.")]
        public string? GifId { get; set; }

        public string? Text { get; set; }

        public int UserId { get; set; }

        public int PostId { get; set; }

    }
}
