using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Models;

namespace SocialMediaWeb.Services.Rag;

public sealed class RagCorpus(ApplicationDbContext db, IOptions<RagOptions> options) : IRagCorpus
{
    public Task<long> VersionAsync(CancellationToken token) => db.RagCorpusStates.AsNoTracking().Where(state => state.Id == 1).Select(state => state.Version).FirstOrDefaultAsync(token);
    // The AI corpus is shared by every member, so it holds public content only: no private accounts,
    // suspended authors or moderator-removed posts and comments.
    private IQueryable<SocialMediaPost> Posts => db.Posts.AsNoTracking().Where(post => post.User != null && !post.User.IsDeleted &&
        post.HiddenAt == null && !post.User.IsPrivate && post.User.SuspendedAt == null &&
        (post.User.Dob == default || post.User.Dob <= DateTime.UtcNow.Date.AddYears(-18)) && (!post.User.EmailConfirmationRequired || post.User.EmailConfirmed));
    private IQueryable<Comment> Comments => db.Comments.AsNoTracking().Where(comment => comment.SocialMediaPost != null && comment.SocialMediaPost.User != null && !comment.SocialMediaPost.User.IsDeleted &&
        comment.HiddenAt == null && comment.SocialMediaPost.HiddenAt == null && !comment.SocialMediaPost.User.IsPrivate && comment.SocialMediaPost.User.SuspendedAt == null &&
        comment.User != null && comment.User.SuspendedAt == null &&
        (comment.SocialMediaPost.User.Dob == default || comment.SocialMediaPost.User.Dob <= DateTime.UtcNow.Date.AddYears(-18)) &&
        (!comment.SocialMediaPost.User.EmailConfirmationRequired || comment.SocialMediaPost.User.EmailConfirmed) && comment.User != null && !comment.User.IsDeleted &&
        (comment.User.Dob == default || comment.User.Dob <= DateTime.UtcNow.Date.AddYears(-18)) && (!comment.User.EmailConfirmationRequired || comment.User.EmailConfirmed));

    public async Task<IReadOnlyList<RagDocument>> ReadAsync(CancellationToken token)
    {
        var posts = await Posts.OrderByDescending(post => post.CreatedAt).ThenByDescending(post => post.Id)
            .Take(Math.Clamp(options.Value.MaxIndexedPosts, 1, 10000)).Select(post => new Raw(post.Id, null, post.UserId!.Value, post.User!.Name ?? post.User.Username ?? "Member", post.Descriprion ?? "", "")).ToListAsync(token);
        var ids = posts.Select(post => post.PostId).ToArray();
        var comments = await Comments.Where(comment => ids.Contains(comment.PostId) && comment.Text != null && comment.Text != "")
            .OrderByDescending(comment => comment.CreatedAt).ThenByDescending(comment => comment.Id).Take(Math.Clamp(options.Value.MaxIndexedComments, 1, 30000))
            .Select(comment => new Raw(comment.PostId, comment.Id, comment.SocialMediaPost!.UserId!.Value, comment.User!.Name ?? comment.User.Username ?? "Member", comment.Text!, comment.SocialMediaPost.Descriprion ?? "")).ToListAsync(token);
        return posts.Concat(comments).SelectMany(Chunk).ToArray();
    }

    public async Task<int[]?> AuthorsAsync(int viewerId, string scope, CancellationToken token) => scope == "following"
        ? (await db.Follows.Where(follow => follow.FollowerId == viewerId).Select(follow => follow.FollowingId).ToListAsync(token)).Append(viewerId).Distinct().Order().ToArray()
        : null;

    public async Task<IReadOnlyList<RagDocument>> ResolveAsync(IReadOnlyList<string> ids, int[]? authorIds, CancellationToken token)
    {
        var keys = ids.Select(id => id.Split(':')).Where(parts => parts.Length == 3 && int.TryParse(parts[1], out _)).ToArray();
        var postIds = keys.Where(parts => parts[0] == "post").Select(parts => int.Parse(parts[1])).ToArray();
        var commentIds = keys.Where(parts => parts[0] == "comment").Select(parts => int.Parse(parts[1])).ToArray();
        var posts = await Posts.Where(post => postIds.Contains(post.Id) && (authorIds == null || authorIds.Contains(post.UserId!.Value)))
            .Select(post => new Raw(post.Id, null, post.UserId!.Value, post.User!.Name ?? post.User.Username ?? "Member", post.Descriprion ?? "", "")).ToListAsync(token);
        var comments = await Comments.Where(comment => commentIds.Contains(comment.Id) && (authorIds == null || authorIds.Contains(comment.SocialMediaPost!.UserId!.Value)))
            .Select(comment => new Raw(comment.PostId, comment.Id, comment.SocialMediaPost!.UserId!.Value, comment.User!.Name ?? comment.User.Username ?? "Member", comment.Text ?? "", comment.SocialMediaPost.Descriprion ?? "")).ToListAsync(token);
        var allowed = ids.ToHashSet();
        return posts.Concat(comments).SelectMany(Chunk).Where(document => allowed.Contains(document.Id)).ToArray();
    }

    private sealed record Raw(int PostId, int? CommentId, int PostAuthorId, string Author, string Body, string Context);
    private static IEnumerable<RagDocument> Chunk(Raw row)
    {
        if (string.IsNullOrWhiteSpace(row.Body)) yield break;
        var text = row.Body[..Math.Min(row.Body.Length, 10000)];
        if (row.CommentId != null && row.Context.Length > 0) text = "Comment: " + text + "\nPost context: " + row.Context[..Math.Min(row.Context.Length, 300)];
        for (int offset = 0, part = 0; offset < text.Length; offset += 880, part++)
            yield return new RagDocument($"{(row.CommentId == null ? "post" : "comment")}:{row.CommentId ?? row.PostId}:{part}", row.PostId, row.CommentId, row.PostAuthorId, row.Author, text.Substring(offset, Math.Min(1000, text.Length - offset)));
    }
}
