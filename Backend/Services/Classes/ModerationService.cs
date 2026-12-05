using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

/// <summary>
/// Member reports and administrator moderation: review reports, remove posts/comments/messages,
/// suspend accounts, and view any account. Every administrator action is written to
/// <see cref="ModerationAction"/> so decisions can be audited.
/// </summary>
public sealed class ModerationService(ApplicationDbContext db, ISocialMediaPost posts, IBlobStorageService? blobStorage = null, ILogger<ModerationService>? logger = null)
{
    // ---------------------------------------------------------------- member reports

    public async Task<int> CreateReportAsync(int reporterId, CreateReportDto dto, CancellationToken token = default)
    {
        if (!ReportTargets.All.Contains(dto.TargetType)) throw new ArgumentException("Choose what you are reporting.");
        if (!ReportReasons.All.Contains(dto.Reason)) throw new ArgumentException("Choose a reason for the report.");
        var details = string.IsNullOrWhiteSpace(dto.Details) ? null : dto.Details.Trim();
        if (details?.Length > 1000) throw new ArgumentException("Details must be 1000 characters or fewer.");

        // Members can only report what they can see, and never their own content.
        (int? owner, string? text, string? media) target = dto.TargetType switch
        {
            ReportTargets.Post => await db.Posts.Where(p => p.Id == dto.TargetId).VisibleTo(db, reporterId)
                .Select(p => new ValueTuple<int?, string?, string?>(p.UserId, p.Descriprion, p.ImagePath)).FirstOrDefaultAsync(token),
            ReportTargets.Comment => await db.Comments.Where(c => c.Id == dto.TargetId).VisibleTo(db, reporterId)
                .Select(c => new ValueTuple<int?, string?, string?>(c.UserId, c.Text ?? (c.GifId != null ? "[GIF]" : "[attachment]"), null)).FirstOrDefaultAsync(token),
            ReportTargets.Message => await db.ChatMessages.Where(m => m.Id == dto.TargetId && m.ReceiverId == reporterId)
                .Select(m => new ValueTuple<int?, string?, string?>(m.SenderId, m.Content, null)).FirstOrDefaultAsync(token),
            // Accounts can be reported even after blocking them.
            _ => await db.Users.Where(u => u.Id == dto.TargetId && !u.IsDeleted)
                .Select(u => new ValueTuple<int?, string?, string?>(u.Id, (u.Name ?? "") + (u.Username != null ? " (@" + u.Username + ")" : "") + (u.Information != null ? ": " + u.Information : ""), u.ImagePath))
                .FirstOrDefaultAsync(token)
        };
        if (target.owner == null && dto.TargetType != ReportTargets.Post) throw new KeyNotFoundException("That content is no longer available.");
        if (target == default) throw new KeyNotFoundException("That content is no longer available.");
        if (target.owner == reporterId) throw new ArgumentException("You can't report your own content.");

        var existing = await db.Reports.Where(r => r.ReporterId == reporterId && r.TargetType == dto.TargetType &&
            r.TargetId == dto.TargetId && r.Status == ReportStatus.Open &&
            (dto.Reason != "Nudity" && dto.Reason != "Impersonation" || r.Reason == dto.Reason)).Select(r => (int?)r.Id).FirstOrDefaultAsync(token);
        if (existing != null) return existing.Value;

        var report = new Report
        {
            ReporterId = reporterId, TargetType = dto.TargetType, TargetId = dto.TargetId, TargetUserId = target.owner,
            Reason = dto.Reason, Details = details,
            ContentSnapshot = target.text?[..Math.Min(target.text.Length, 2000)],
            MediaSnapshot = target.media?[..Math.Min(target.media.Length, 1000)]
        };
        db.Reports.Add(report);
        await db.SaveChangesAsync(token);
        logger?.LogWarning("Member grievance received, case {ReportId}", report.Id);
        return report.Id;
    }

    // ---------------------------------------------------------------- reports queue

    public async Task<List<AdminReportDto>> ListReportsAsync(string? status, int skip, int take, CancellationToken token = default)
    {
        var query = db.Reports.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && status != "All") query = query.Where(r => r.Status == status);
        var rows = await query.OrderBy(r => r.Status == ReportStatus.Open ? 0 : 1)
            .ThenBy(r => r.Status == ReportStatus.Open
                ? (r.Reason == "Nudity" || r.Reason == "Impersonation" ? r.CreatedAt.AddHours(2) : r.CreatedAt.AddHours(36))
                : DateTime.MaxValue)
            .ThenByDescending(r => r.ResolvedAt ?? r.CreatedAt).ThenBy(r => r.Id)
            .Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, 100)).ToListAsync(token);
        return await ToDtosAsync(rows, token);
    }

    public async Task<AdminReportDto> ResolveReportAsync(int adminId, int reportId, ResolveReportDto dto, CancellationToken token = default)
    {
        if (!ReportActions.All.Contains(dto.Action)) throw new ArgumentException("Choose an action.");
        var report = await db.Reports.FirstOrDefaultAsync(r => r.Id == reportId, token) ?? throw new KeyNotFoundException("Report not found.");
        if (report.Status != ReportStatus.Open) throw new InvalidOperationException("This report has already been resolved.");
        var note = Clean(dto.Note);

        if (dto.Action is ReportActions.RemoveContent or ReportActions.RemoveAndSuspend)
            await RemoveTargetAsync(adminId, report.TargetType, report.TargetId, note, report.Id, token);
        if (dto.Action is ReportActions.SuspendUser or ReportActions.RemoveAndSuspend)
        {
            if (report.TargetUserId is not int owner) throw new InvalidOperationException("This report has no account to suspend.");
            await SuspendAsync(adminId, owner, note ?? $"Report #{report.Id}: {report.Reason}", report.Id, token, save: false);
        }

        var outcome = dto.Action == ReportActions.Dismiss ? ReportStatus.Dismissed : ReportStatus.Actioned;
        var now = DateTime.UtcNow;
        Close(report, outcome, adminId, note, now);
        if (outcome == ReportStatus.Actioned && dto.Action != ReportActions.SuspendUser)
        {
            // Removing the content settles every other open report about it.
            foreach (var other in await db.Reports.Where(r => r.Id != report.Id && r.Status == ReportStatus.Open &&
                         r.TargetType == report.TargetType && r.TargetId == report.TargetId).ToListAsync(token))
                Close(other, ReportStatus.Actioned, adminId, $"Resolved with report #{report.Id}.", now);
        }
        if (dto.Action == ReportActions.Dismiss) Log(adminId, "DismissReport", "Report", report.Id, note, report.Id);
        await db.SaveChangesAsync(token);
        return (await ToDtosAsync([report], token))[0];
    }

    // ---------------------------------------------------------------- direct actions

    public Task SetPostHiddenAsync(int adminId, int postId, bool hidden, string? note, CancellationToken token = default) =>
        SetHiddenAsync(adminId, ReportTargets.Post, postId, hidden, Clean(note), null, token);

    public Task SetCommentHiddenAsync(int adminId, int commentId, bool hidden, string? note, CancellationToken token = default) =>
        SetHiddenAsync(adminId, ReportTargets.Comment, commentId, hidden, Clean(note), null, token);

    public Task SuspendAsync(int adminId, int userId, string? reason, CancellationToken token = default) =>
        SuspendAsync(adminId, userId, Clean(reason), null, token, save: true);

    public async Task UnsuspendAsync(int adminId, int userId, string? note, CancellationToken token = default)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, token) ?? throw new KeyNotFoundException("User cannot be found");
        if (user.SuspendedAt == null) return;
        user.SuspendedAt = null;
        user.SuspensionReason = null;
        Log(adminId, "Unsuspend", ReportTargets.User, userId, Clean(note), null);
        await db.SaveChangesAsync(token);
    }

    // ---------------------------------------------------------------- accounts

    public async Task<ModerationSummaryDto> SummaryAsync(CancellationToken token = default) => new()
    {
        OpenReports = await db.Reports.CountAsync(r => r.Status == ReportStatus.Open, token),
        SuspendedAccounts = await db.Users.CountAsync(u => !u.IsDeleted && u.SuspendedAt != null, token),
        TotalAccounts = await db.Users.CountAsync(u => !u.IsDeleted && u.Role != "Admin", token),
        PrivateAccounts = await db.Users.CountAsync(u => !u.IsDeleted && u.Role != "Admin" && u.IsPrivate, token)
    };

    public async Task<List<AdminUserListItemDto>> ListUsersAsync(string? query, string? filter, int skip, int take, CancellationToken token = default)
    {
        var users = db.Users.AsNoTracking().Where(u => !u.IsDeleted);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var pattern = SearchText.Contains(query.Trim().TrimStart('@'));
            users = users.Where(u => (u.Name != null && EF.Functions.Like(u.Name, pattern)) || (u.Username != null && EF.Functions.Like(u.Username, pattern)) ||
                                     (u.Email != null && EF.Functions.Like(u.Email, pattern)));
        }
        users = filter switch
        {
            "suspended" => users.Where(u => u.SuspendedAt != null),
            "private" => users.Where(u => u.IsPrivate),
            "reported" => users.Where(u => db.Reports.Any(r => r.TargetUserId == u.Id && r.Status == ReportStatus.Open)),
            _ => users
        };
        var rows = await users
            .OrderByDescending(u => db.Reports.Count(r => r.TargetUserId == u.Id && r.Status == ReportStatus.Open))
            .ThenBy(u => u.Name).ThenBy(u => u.Id)
            .Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, 100))
            .Select(u => new AdminUserListItemDto
            {
                Id = u.Id, Name = u.Name, Username = u.Username, Email = u.Email, ImagePath = u.ImagePath, Role = u.Role,
                IsPrivate = u.IsPrivate, IsSuspended = u.SuspendedAt != null, EmailConfirmed = u.EmailConfirmed,
                PostCount = db.Posts.Count(p => p.UserId == u.Id),
                OpenReportCount = db.Reports.Count(r => r.TargetUserId == u.Id && r.Status == ReportStatus.Open)
            }).ToListAsync(token);
        foreach (var row in rows) row.ImagePath = Url(row.ImagePath);
        return rows;
    }

    /// <summary>Full account view for administrators, including private accounts' posts and removed content.</summary>
    public async Task<AdminUserDetailDto> GetUserAsync(int adminId, int userId, CancellationToken token = default)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, token)
            ?? throw new KeyNotFoundException("User cannot be found");
        var reports = await db.Reports.AsNoTracking().Where(r => r.TargetUserId == userId)
            .OrderByDescending(r => r.CreatedAt).Take(50).ToListAsync(token);
        return new AdminUserDetailDto
        {
            Id = user.Id, Name = user.Name, Username = user.Username, Email = user.Email, EmailConfirmed = user.EmailConfirmed,
            PhoneNumber = user.PhoneNumber, Dob = user.Dob == default ? null : user.Dob, Information = user.Information,
            ImagePath = Url(user.ImagePath), Role = user.Role, IsPrivate = user.IsPrivate,
            SuspendedAt = user.SuspendedAt, SuspensionReason = user.SuspensionReason,
            AcceptedPolicyVersion = user.AcceptedPolicyVersion, TermsAcceptedAt = user.TermsAcceptedAt,
            FollowersCount = await db.Follows.CountAsync(f => f.FollowingId == userId, token),
            FollowingCount = await db.Follows.CountAsync(f => f.FollowerId == userId, token),
            FriendsCount = await db.Friends.CountAsync(f => f.IsAccepted && (f.SenderId == userId || f.ReceiverId == userId), token),
            BlockedByCount = await db.Blocks.CountAsync(b => b.BlockedId == userId, token),
            // The admin role bypasses privacy and removal filters in Audience.
            Posts = await posts.GetUserPostsAsync(userId, adminId),
            ReportsAgainst = await ToDtosAsync(reports, token),
            History = await HistoryQuery().Where(a => (a.TargetType == ReportTargets.User && a.TargetId == userId) ||
                (a.TargetType == ReportTargets.Post && db.Posts.Any(p => p.Id == a.TargetId && p.UserId == userId)) ||
                (a.TargetType == ReportTargets.Comment && db.Comments.Any(c => c.Id == a.TargetId && c.UserId == userId)))
                .Take(50).ToListAsync(token)
        };
    }

    public Task<List<ModerationActionDto>> ListHistoryAsync(int skip, int take, CancellationToken token = default) =>
        HistoryQuery().Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, 100)).ToListAsync(token);

    // ---------------------------------------------------------------- helpers

    private IQueryable<ModerationActionDto> HistoryQuery() => db.ModerationActions.AsNoTracking()
        .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
        .Select(a => new ModerationActionDto
        {
            Id = a.Id, Action = a.Action, TargetType = a.TargetType, TargetId = a.TargetId, ReportId = a.ReportId, Note = a.Note, CreatedAt = a.CreatedAt,
            Moderator = db.Users.Where(u => u.Id == a.ModeratorId).Select(u => new AdminPersonDto { Id = u.Id, Name = u.Name, Username = u.Username }).FirstOrDefault()
        });

    private async Task RemoveTargetAsync(int adminId, string type, int id, string? note, int? reportId, CancellationToken token)
    {
        if (type == ReportTargets.Message)
        {
            var message = await db.ChatMessages.FirstOrDefaultAsync(m => m.Id == id, token);
            if (message != null)
            {
                await PreserveAsync(type, id, new { message.Content, message.SenderId, message.ReceiverId, message.SentAt, message.MessageId }, message.AttachmentId, token);
                db.ChatMessages.Remove(message);
            }
            Log(adminId, "DeleteMessage", type, id, note, reportId);
            return;
        }
        if (type == ReportTargets.User) throw new InvalidOperationException("Accounts are suspended, not removed. Choose Suspend account.");
        await SetHiddenAsync(adminId, type, id, true, note, reportId, token, save: false);
    }

    private async Task PreserveAsync(string kind, int id, object content, Guid? attachmentId, CancellationToken token)
    {
        var attachment = attachmentId == null ? null : await db.MediaAttachments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId, token);
        db.RetainedRecords.Add(new RetainedRecord { Kind = kind, SourceId = id,
            Payload = System.Text.Json.JsonSerializer.Serialize(new { content, attachment }) });
    }

    private async Task SetHiddenAsync(int adminId, string type, int id, bool hidden, string? note, int? reportId, CancellationToken token, bool save = true)
    {
        var now = hidden ? DateTime.UtcNow : (DateTime?)null;
        if (type == ReportTargets.Post)
        {
            var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id, token) ?? throw new KeyNotFoundException("Post not found.");
            if (hidden && post.HiddenAt == null)
                await PreserveAsync(type, id, new { post.UserId, post.Descriprion, post.AltText, post.ImagePath, post.MusicPath, post.CreatedAt }, null, token);
            post.HiddenAt = now;
        }
        else
        {
            var comment = await db.Comments.FirstOrDefaultAsync(c => c.Id == id, token) ?? throw new KeyNotFoundException("Comment not found.");
            if (hidden && comment.HiddenAt == null)
                await PreserveAsync(type, id, new { comment.UserId, comment.PostId, comment.Text, comment.GifId, comment.CreatedAt }, comment.AttachmentId, token);
            comment.HiddenAt = now;
        }
        Log(adminId, (hidden ? "Remove" : "Restore") + type, type, id, note, reportId);
        if (save) await db.SaveChangesAsync(token);
    }

    private async Task SuspendAsync(int adminId, int userId, string? reason, int? reportId, CancellationToken token, bool save)
    {
        if (userId == adminId) throw new InvalidOperationException("You can't suspend your own account.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, token) ?? throw new KeyNotFoundException("User cannot be found");
        if (user.Role == "Admin") throw new InvalidOperationException("Administrator accounts can't be suspended here.");
        if (user.SuspendedAt == null)
        {
            user.SuspendedAt = DateTime.UtcNow;
            user.SessionVersion++; // Signs the account out everywhere immediately.
        }
        user.SuspensionReason = reason;
        Log(adminId, "Suspend", ReportTargets.User, userId, reason, reportId);
        if (save) await db.SaveChangesAsync(token);
    }

    private void Log(int adminId, string action, string type, int id, string? note, int? reportId) =>
        db.ModerationActions.Add(new ModerationAction { ModeratorId = adminId, Action = action, TargetType = type, TargetId = id, Note = note, ReportId = reportId });

    private static void Close(Report report, string status, int adminId, string? note, DateTime now)
    {
        report.Status = status;
        report.ResolvedAt = now;
        report.ResolvedById = adminId;
        report.ResolutionNote = note;
    }

    private async Task<List<AdminReportDto>> ToDtosAsync(List<Report> reports, CancellationToken token)
    {
        var userIds = reports.SelectMany(r => new[] { (int?)r.ReporterId, r.TargetUserId }).OfType<int>().Distinct().ToList();
        var people = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new AdminPersonDto { Id = u.Id, Name = u.Name, Username = u.Username, ImagePath = u.ImagePath, IsSuspended = u.SuspendedAt != null })
            .ToDictionaryAsync(u => u.Id, token);
        foreach (var person in people.Values) person.ImagePath = Url(person.ImagePath);
        var result = new List<AdminReportDto>();
        foreach (var r in reports)
        {
            var removed = r.TargetType switch
            {
                ReportTargets.Post => !await db.Posts.AnyAsync(p => p.Id == r.TargetId && p.HiddenAt == null, token),
                ReportTargets.Comment => !await db.Comments.AnyAsync(c => c.Id == r.TargetId && c.HiddenAt == null, token),
                ReportTargets.Message => !await db.ChatMessages.AnyAsync(m => m.Id == r.TargetId, token),
                _ => false
            };
            result.Add(new AdminReportDto
            {
                Id = r.Id, TargetType = r.TargetType, TargetId = r.TargetId, Reason = r.Reason, Details = r.Details,
                ContentSnapshot = r.ContentSnapshot, MediaSnapshot = Url(r.MediaSnapshot), Status = r.Status, CreatedAt = r.CreatedAt,
                ResolvedAt = r.ResolvedAt, ResolutionNote = r.ResolutionNote, ContentRemoved = removed,
                Reporter = people.GetValueOrDefault(r.ReporterId),
                TargetUser = r.TargetUserId is int owner ? people.GetValueOrDefault(owner) : null,
                OpenReportsOnTarget = await db.Reports.CountAsync(o => o.TargetType == r.TargetType && o.TargetId == r.TargetId && o.Status == ReportStatus.Open, token)
            });
        }
        return result;
    }

    private string? Url(string? path) => blobStorage?.ToPublicUrl(path) ?? path;
    private static string? Clean(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 500)];
}
