using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Models;

public sealed class MediaAttachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int OwnerId { get; set; }
    [MaxLength(200)] public string BlobName { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(16)] public string Type { get; set; } = "";
    [MaxLength(100)] public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
