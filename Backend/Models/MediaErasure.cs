using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Models;

// Durable outbox: SQL erasure and this queue commit together; blob failures retry.
public sealed class MediaErasure
{
    public long Id { get; set; }
    [MaxLength(40)] public string Container { get; set; } = "";
    [MaxLength(1000)] public string Path { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public int Attempts { get; set; }
}
