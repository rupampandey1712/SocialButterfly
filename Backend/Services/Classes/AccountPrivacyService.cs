using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;

namespace SocialMediaWeb.Services.Classes;

public sealed class AccountPrivacyService(ApplicationDbContext db)
{
    private async Task<User> Reauthenticate(int id, string password, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct);
        if (user == null || string.IsNullOrEmpty(user.PasswordHash) || !PasswordSecurity.Verify(password, user.PasswordHash))
            throw new UnauthorizedAccessException("Your current password was incorrect.");
        return user;
    }

    public async Task<object> ExportAsync(int id, string password, CancellationToken ct = default)
    {
        var user = await Reauthenticate(id, password, ct);
        return new
        {
            exportedAt = DateTime.UtcNow,
            account = new { user.Id, user.Name, user.Username, user.Email, user.PhoneNumber, user.Dob, user.Information,
                user.ImagePath, user.Theme, user.AcceptedPolicyVersion, user.TermsAcceptedAt, user.PrivacyAcknowledgedAt,
                user.MuteLikeNotifications, user.MuteCommentNotifications, user.MuteFollowNotifications, user.MuteNewPostNotifications, user.IsPrivate },
            posts = await db.Posts.Where(p => p.UserId == id).Select(p => new { p.Id, p.Descriprion, p.AltText, p.ImagePath, p.MusicPath, p.CreatedAt }).ToListAsync(ct),
            comments = await db.Comments.Where(c => c.UserId == id).Select(c => new { c.Id, c.PostId, c.Text, c.GifId, c.CreatedAt }).ToListAsync(ct),
            messages = await db.ChatMessages.Where(m => m.SenderId == id).Select(m => new { m.MessageId, m.ReceiverId, m.Content, m.SentAt, m.AttachmentId }).ToListAsync(ct),
            attachments = await db.MediaAttachments.Where(a => a.OwnerId == id).Select(a => new { a.Id, a.Name, a.Type, a.ContentType, a.Size, a.CreatedAt }).ToListAsync(ct),
            stories = await db.Stories.Where(s => s.UserId == id).Select(s => new { s.Id, s.Caption, s.MediaPath, s.CreatedAt, s.ExpiresAt }).ToListAsync(ct),
            following = await db.Follows.Where(f => f.FollowerId == id).Select(f => f.FollowingId).ToListAsync(ct),
            likes = await db.Likes.Where(l => l.UserId == id).Select(l => l.PostId).ToListAsync(ct),
            blockedAccounts = await db.Blocks.Where(b => b.BlockerId == id).Select(b => new { b.BlockedId, b.CreatedAt }).ToListAsync(ct),
            messageRequestsSent = await db.MessageRequests.Where(r => r.SenderId == id).Select(r => new { r.ReceiverId, r.Status, r.CreatedAt }).ToListAsync(ct),
            reportsFiled = await db.Reports.Where(r => r.ReporterId == id).Select(r => new { r.TargetType, r.TargetId, r.Reason, r.Details, r.Status, r.CreatedAt }).ToListAsync(ct),
            imageRequests = await db.GeneratedImages.Where(g => g.UserId == id).Select(g => new { g.Id, g.Prompt, g.Style, g.ImagePath, g.CreatedAt }).ToListAsync(ct)
        };
    }

    public async Task DeleteAsync(int id, PrivacyPasswordDto dto, CancellationToken ct = default)
    {
        if (dto.Confirmation != "DELETE") throw new ArgumentException("Type DELETE to confirm permanent account deletion.");
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
        var user = await Reauthenticate(id, dto.Password, ct);
        if (user.Role == "Admin") throw new InvalidOperationException("Transfer administration to another verified administrator before requesting account erasure through the privacy contact.");
        var identities = await db.ExternalLogins.Where(l => l.UserId == id)
            .Select(l => new { l.Provider, l.ProviderKey, l.Email }).ToListAsync(ct);
        db.RetainedRecords.Add(new RetainedRecord {
            Kind = "Registration", SourceId = id,
            Payload = System.Text.Json.JsonSerializer.Serialize(new {
                user.Name, user.Username, user.Email, user.PhoneNumber, user.Dob, identities,
                user.AcceptedPolicyVersion, user.TermsAcceptedAt, user.PrivacyAcknowledgedAt
            })
        });
        var posts = await db.Posts.Where(p => p.UserId == id).ToListAsync(ct);
        var postIds = posts.Select(p => p.Id).ToArray();
        var stories = await db.Stories.Where(s => s.UserId == id).ToListAsync(ct);
        var storyIds = stories.Select(s => s.Id).ToArray();
        var attachments = await db.MediaAttachments.Where(a => a.OwnerId == id).ToListAsync(ct);
        var attachmentIds = attachments.Select(a => a.Id).ToArray();
        var images = await db.GeneratedImages.Where(g => g.UserId == id).ToListAsync(ct);
        void Erase(string? path, string container)
        {
            if (!string.IsNullOrWhiteSpace(path)) db.MediaErasures.Add(new MediaErasure { Path = path, Container = container });
        }
        Erase(user.ImagePath, "profile-images");
        foreach (var post in posts) { Erase(post.ImagePath, ServicesContainer(post.ImagePath)); Erase(post.MusicPath, "music"); }
        foreach (var story in stories) { Erase(story.MediaPath, "stories"); Erase(story.MusicPath, "music"); }
        foreach (var image in images) Erase(image.ImagePath, "ai-images");
        foreach (var attachment in attachments) Erase(attachment.BlobName, "private-attachments");
        db.Notifications.RemoveRange(await db.Notifications.Where(n => n.ActorId == id || n.RecipientId == id || n.PostId != null && postIds.Contains(n.PostId.Value)).ToListAsync(ct));
        db.ChatMessages.RemoveRange(await db.ChatMessages.Where(m => m.SenderId == id || m.ReceiverId == id || m.AttachmentId != null && attachmentIds.Contains(m.AttachmentId.Value)).ToListAsync(ct));
        db.Comments.RemoveRange(await db.Comments.Where(c => c.UserId == id || postIds.Contains(c.PostId) || c.AttachmentId != null && attachmentIds.Contains(c.AttachmentId.Value)).ToListAsync(ct));
        db.Likes.RemoveRange(await db.Likes.Where(l => l.UserId == id || postIds.Contains(l.PostId)).ToListAsync(ct));
        db.StoryViews.RemoveRange(await db.StoryViews.Where(v => v.ViewerId == id || storyIds.Contains(v.StoryId)).ToListAsync(ct));
        db.Follows.RemoveRange(await db.Follows.Where(f => f.FollowerId == id || f.FollowingId == id).ToListAsync(ct));
        db.Friends.RemoveRange(await db.Friends.Where(f => f.SenderId == id || f.ReceiverId == id).ToListAsync(ct));
        db.VerificationCodes.RemoveRange(await db.VerificationCodes.Where(v => v.UserId == id).ToListAsync(ct));
        db.Blocks.RemoveRange(await db.Blocks.Where(b => b.BlockerId == id || b.BlockedId == id).ToListAsync(ct));
        db.MessageRequests.RemoveRange(await db.MessageRequests.Where(r => r.SenderId == id || r.ReceiverId == id).ToListAsync(ct));
        // Social identities and second factors go too: the provider account can then sign up afresh.
        db.ExternalLogins.RemoveRange(await db.ExternalLogins.Where(l => l.UserId == id).ToListAsync(ct));
        db.MfaRecoveryCodes.RemoveRange(await db.MfaRecoveryCodes.Where(c => c.UserId == id).ToListAsync(ct));
        // Open complaints stay in the moderation queue after either party leaves.
        var closedReports = await db.Reports.Where(r => r.Status != ReportStatus.Open &&
            (r.ReporterId == id || r.TargetUserId == id)).ToListAsync(ct);
        foreach (var report in closedReports)
            db.RetainedRecords.Add(new RetainedRecord { Kind = "Report", SourceId = report.Id,
                Payload = System.Text.Json.JsonSerializer.Serialize(new { report.TargetType, report.TargetId,
                    report.ReporterId, report.TargetUserId, report.Reason, report.Details, report.ContentSnapshot,
                    report.MediaSnapshot, report.Status, report.CreatedAt, report.ResolvedAt }) });
        db.Reports.RemoveRange(closedReports);
        db.Posts.RemoveRange(posts); db.Stories.RemoveRange(stories); db.GeneratedImages.RemoveRange(images); db.MediaAttachments.RemoveRange(attachments);
        if (user.GuardianConsentId != null)
        {
            var consent = await db.GuardianConsents.SingleOrDefaultAsync(g => g.Id == user.GuardianConsentId, ct);
            if (consent != null) { user.GuardianConsentId = null; db.GuardianConsents.Remove(consent); }
        }
        user.IsDeleted = true; user.SessionVersion++;
        user.Name = "Deleted account"; user.Username = null; user.Email = null; user.PhoneNumber = null;
        user.PasswordHash = null; user.ImagePath = null; user.Information = null; user.Dob = default;
        user.MfaEnabled = false; user.MfaEnabledAt = null; user.TotpSecretProtected = null; user.TotpLastUsedStep = null;
        user.EmailConfirmed = false; user.PhoneConfirmed = false; user.Theme = "system";
        user.AcceptedPolicyVersion = null; user.TermsAcceptedAt = null; user.PrivacyAcknowledgedAt = null;
        user.IsPrivate = false; user.SuspensionReason = null;
        await db.SaveChangesAsync(ct); // Includes RAG corpus revision and the media cleanup outbox.
        if (transaction != null) await transaction.CommitAsync(ct);
    }

    private static string ServicesContainer(string? path) => path?.Contains("/ai-images/", StringComparison.OrdinalIgnoreCase) == true ? "ai-images" : path?.Contains("/music/", StringComparison.OrdinalIgnoreCase) == true ? "music" : "post-images";
}
