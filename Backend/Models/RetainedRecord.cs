using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace SocialMediaWeb.Models;

// Operational evidence, excluded from application views and account exports.
[Index(nameof(ExpiresAt))]
public sealed class RetainedRecord
{
    public long Id { get; set; }
    [MaxLength(32)] public required string Kind { get; set; }
    public int SourceId { get; set; }
    public required string Payload { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    // An operator can suspend expiry for a preservation order.
    public DateTime? ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(180);
}
