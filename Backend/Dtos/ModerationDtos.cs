using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Dtos;

public sealed class CreateReportDto
{
    [Required, MaxLength(10)] public string TargetType { get; set; } = "";
    public int TargetId { get; set; }
    [Required, MaxLength(20)] public string Reason { get; set; } = "";
    [MaxLength(1000)] public string? Details { get; set; }
}

public static class ReportActions
{
    public const string Dismiss = "Dismiss";
    public const string RemoveContent = "RemoveContent";
    public const string SuspendUser = "SuspendUser";
    public const string RemoveAndSuspend = "RemoveAndSuspend";
    public static readonly string[] All = [Dismiss, RemoveContent, SuspendUser, RemoveAndSuspend];
}

public sealed class ResolveReportDto
{
    [Required, MaxLength(20)] public string Action { get; set; } = "";
    [MaxLength(500)] public string? Note { get; set; }
}

public sealed class ModerationNoteDto
{
    [MaxLength(500)] public string? Note { get; set; }
}

public sealed class AdminPersonDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public string? Username { get; set; }
    public string? ImagePath { get; set; }
    public bool IsSuspended { get; set; }
}

public sealed class AdminReportDto
{
    public int Id { get; set; }
    public string TargetType { get; set; } = "";
    public int TargetId { get; set; }
    public AdminPersonDto? TargetUser { get; set; }
    public AdminPersonDto? Reporter { get; set; }
    public string Reason { get; set; } = "";
    public string? Details { get; set; }
    public string? ContentSnapshot { get; set; }
    public string? MediaSnapshot { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? ReviewDueAt => Status == "Open" ? DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc).AddHours(Reason is "Nudity" or "Impersonation" ? 2 : 36) : null;
    public DateTime? ResolvedAt { get; set; }
    public string? ResolutionNote { get; set; }
    /// <summary>Whether the content has already been removed (or no longer exists).</summary>
    public bool ContentRemoved { get; set; }
    public int OpenReportsOnTarget { get; set; }
}

public sealed class AdminUserListItemDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public string? Username { get; set; }
    public string? Email { get; set; }
    public string? ImagePath { get; set; }
    public string? Role { get; set; }
    public bool IsPrivate { get; set; }
    public bool IsSuspended { get; set; }
    public bool EmailConfirmed { get; set; }
    public int PostCount { get; set; }
    public int OpenReportCount { get; set; }
}

/// <summary>Everything an administrator needs to review an account. Private messages are not included.</summary>
public sealed class AdminUserDetailDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public string? Username { get; set; }
    public string? Email { get; set; }
    public bool EmailConfirmed { get; set; }
    public string? PhoneNumber { get; set; }
    public DateTime? Dob { get; set; }
    public string? Information { get; set; }
    public string? ImagePath { get; set; }
    public string? Role { get; set; }
    public bool IsPrivate { get; set; }
    public DateTime? SuspendedAt { get; set; }
    public string? SuspensionReason { get; set; }
    public string? AcceptedPolicyVersion { get; set; }
    public DateTime? TermsAcceptedAt { get; set; }
    public int FollowersCount { get; set; }
    public int FollowingCount { get; set; }
    public int FriendsCount { get; set; }
    public int BlockedByCount { get; set; }
    public List<PostFeedDto> Posts { get; set; } = [];
    public List<AdminReportDto> ReportsAgainst { get; set; } = [];
    public List<ModerationActionDto> History { get; set; } = [];
}

public sealed class ModerationActionDto
{
    public int Id { get; set; }
    public AdminPersonDto? Moderator { get; set; }
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public int TargetId { get; set; }
    public int? ReportId { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class ModerationSummaryDto
{
    public int OpenReports { get; set; }
    public int SuspendedAccounts { get; set; }
    public int TotalAccounts { get; set; }
    public int PrivateAccounts { get; set; }
}
