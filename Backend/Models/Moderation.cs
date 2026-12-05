using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Models;

/// <summary>One member blocking another. Blocks apply in both directions for visibility and contact.</summary>
public sealed class Block
{
    public int Id { get; set; }
    public int BlockerId { get; set; }
    public User? Blocker { get; set; }
    public int BlockedId { get; set; }
    public User? Blocked { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class MessageRequestStatus
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Declined = "Declined";
}

/// <summary>
/// Permission for a non-friend to message someone. The recipient sees who is asking but not the
/// messages until they accept.
/// </summary>
public sealed class MessageRequest
{
    public int Id { get; set; }
    public int SenderId { get; set; }
    public User? Sender { get; set; }
    public int ReceiverId { get; set; }
    public User? Receiver { get; set; }
    [MaxLength(10)] public string Status { get; set; } = MessageRequestStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RespondedAt { get; set; }
}

public static class ReportTargets
{
    public const string Post = "Post";
    public const string Comment = "Comment";
    public const string Message = "Message";
    public const string User = "User";
    public static readonly string[] All = [Post, Comment, Message, User];
}

public static class ReportReasons
{
    public static readonly string[] All =
        ["Spam", "Harassment", "Hate", "Nudity", "Violence", "SelfHarm", "Copyright", "Impersonation", "Scam", "Other"];
}

public static class ReportStatus
{
    public const string Open = "Open";
    public const string Actioned = "Actioned";
    public const string Dismissed = "Dismissed";
}

/// <summary>A member's report about content or an account, reviewed by administrators.</summary>
public sealed class Report
{
    public int Id { get; set; }
    public int ReporterId { get; set; }
    public User? Reporter { get; set; }
    [MaxLength(10)] public string TargetType { get; set; } = "";
    public int TargetId { get; set; }
    /// <summary>Owner of the reported content (or the reported account).</summary>
    public int? TargetUserId { get; set; }
    [MaxLength(20)] public string Reason { get; set; } = "";
    [MaxLength(1000)] public string? Details { get; set; }
    /// <summary>Copy of the reported text at report time, so evidence survives edits and removal.</summary>
    [MaxLength(2000)] public string? ContentSnapshot { get; set; }
    [MaxLength(1000)] public string? MediaSnapshot { get; set; }
    [MaxLength(10)] public string Status { get; set; } = ReportStatus.Open;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public int? ResolvedById { get; set; }
    [MaxLength(500)] public string? ResolutionNote { get; set; }
}

/// <summary>Audit trail of every moderator action.</summary>
public sealed class ModerationAction
{
    public int Id { get; set; }
    public int ModeratorId { get; set; }
    [MaxLength(30)] public string Action { get; set; } = "";
    [MaxLength(10)] public string TargetType { get; set; } = "";
    public int TargetId { get; set; }
    public int? ReportId { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
