using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Models;

namespace SocialMediaWeb.Services.Classes;

/// <summary>
/// The single source of truth for who may see what. Every query that returns members' content goes
/// through these filters so private accounts, blocks, suspensions and moderator removals apply
/// everywhere the same way. All rules translate to SQL; the viewer's admin role is read from the
/// database inside the same query, so a revoked role takes effect immediately.
///
/// * Private account: posts, stories, comments on those posts and connection lists are visible to
///   the author, accepted friends and administrators.
/// * Block (either direction): neither member sees the other's profile or content. Admins are exempt.
/// * Suspended author or moderator-hidden content: visible only to administrators.
/// * "Administrator" here means an admin account with two-factor authentication on (see AdminMfaPolicy).
/// </summary>
public static class Audience
{
    public static IQueryable<User> VisibleTo(this IQueryable<User> users, ApplicationDbContext db, int? viewerId)
    {
        var v = viewerId ?? 0;
        return users.Where(u => !u.IsDeleted && (
            db.Users.Any(a => a.Id == v && a.Role == "Admin" && a.MfaEnabled) ||
            u.Id == v ||
            (u.SuspendedAt == null &&
             !db.Blocks.Any(b => (b.BlockerId == v && b.BlockedId == u.Id) || (b.BlockerId == u.Id && b.BlockedId == v)))));
    }

    /// <summary>Members whose posts, stories and connection lists the viewer may see.</summary>
    public static IQueryable<User> ContentVisibleTo(this IQueryable<User> users, ApplicationDbContext db, int? viewerId)
    {
        var v = viewerId ?? 0;
        return users.VisibleTo(db, viewerId).Where(u =>
            !u.IsPrivate || u.Id == v ||
            db.Users.Any(a => a.Id == v && a.Role == "Admin" && a.MfaEnabled) ||
            db.Friends.Any(f => f.IsAccepted && ((f.SenderId == v && f.ReceiverId == u.Id) || (f.SenderId == u.Id && f.ReceiverId == v))));
    }

    public static IQueryable<SocialMediaPost> VisibleTo(this IQueryable<SocialMediaPost> posts, ApplicationDbContext db, int? viewerId)
    {
        var v = viewerId ?? 0;
        var authors = db.Users.ContentVisibleTo(db, viewerId).Select(u => u.Id);
        return posts.Where(p =>
            (db.Users.Any(a => a.Id == v && a.Role == "Admin" && a.MfaEnabled) && (p.User == null || !p.User.IsDeleted)) ||
            (p.HiddenAt == null && (p.UserId == null || authors.Contains(p.UserId.Value))));
    }

    public static IQueryable<Comment> VisibleTo(this IQueryable<Comment> comments, ApplicationDbContext db, int? viewerId)
    {
        var v = viewerId ?? 0;
        var posts = db.Posts.VisibleTo(db, viewerId).Select(p => p.Id);
        var commenters = db.Users.VisibleTo(db, viewerId).Select(u => u.Id);
        return comments.Where(c => posts.Contains(c.PostId) && (
            db.Users.Any(a => a.Id == v && a.Role == "Admin" && a.MfaEnabled) ||
            (c.HiddenAt == null && commenters.Contains(c.UserId))));
    }

    public static IQueryable<Story> VisibleTo(this IQueryable<Story> stories, ApplicationDbContext db, int? viewerId)
    {
        var authors = db.Users.ContentVisibleTo(db, viewerId).Select(u => u.Id);
        return stories.Where(s => authors.Contains(s.UserId));
    }

    public static Task<bool> CanSeePostAsync(ApplicationDbContext db, int postId, int? viewerId, CancellationToken token = default) =>
        db.Posts.Where(p => p.Id == postId).VisibleTo(db, viewerId).AnyAsync(token);

    public static Task<bool> CanSeeContentOfAsync(ApplicationDbContext db, int userId, int? viewerId, CancellationToken token = default) =>
        db.Users.Where(u => u.Id == userId).ContentVisibleTo(db, viewerId).AnyAsync(token);

    public static Task<bool> IsBlockedAsync(ApplicationDbContext db, int a, int b, CancellationToken token = default) =>
        db.Blocks.AnyAsync(x => (x.BlockerId == a && x.BlockedId == b) || (x.BlockerId == b && x.BlockedId == a), token);

    public static Task<bool> AreFriendsAsync(ApplicationDbContext db, int a, int b, CancellationToken token = default) =>
        db.Friends.AnyAsync(f => f.IsAccepted && ((f.SenderId == a && f.ReceiverId == b) || (f.SenderId == b && f.ReceiverId == a)), token);
}
