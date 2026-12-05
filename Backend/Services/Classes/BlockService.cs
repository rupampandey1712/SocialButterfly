using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

/// <summary>
/// Member-to-member blocking. A block hides both members from each other (profiles, posts,
/// stories, comments, search, suggestions, notifications) and prevents follows, friend requests
/// and messages. Existing connections between them are removed.
/// </summary>
public sealed class BlockService(ApplicationDbContext db, IBlobStorageService? blobStorage = null)
{
    public async Task BlockAsync(int blockerId, int targetId, CancellationToken token = default)
    {
        if (blockerId == targetId) throw new ArgumentException("You can't block yourself.");
        if (!await db.Users.AnyAsync(u => u.Id == targetId && !u.IsDeleted, token)) throw new KeyNotFoundException("User cannot be found");
        if (await db.Blocks.AnyAsync(b => b.BlockerId == blockerId && b.BlockedId == targetId, token)) return;

        db.Blocks.Add(new Block { BlockerId = blockerId, BlockedId = targetId });
        db.Follows.RemoveRange(await db.Follows.Where(f =>
            (f.FollowerId == blockerId && f.FollowingId == targetId) || (f.FollowerId == targetId && f.FollowingId == blockerId)).ToListAsync(token));
        db.Friends.RemoveRange(await db.Friends.Where(f =>
            (f.SenderId == blockerId && f.ReceiverId == targetId) || (f.SenderId == targetId && f.ReceiverId == blockerId)).ToListAsync(token));
        db.MessageRequests.RemoveRange(await db.MessageRequests.Where(r =>
            (r.SenderId == blockerId && r.ReceiverId == targetId) || (r.SenderId == targetId && r.ReceiverId == blockerId)).ToListAsync(token));
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException) { /* A concurrent identical block won the unique index; the result is the same. */ }
    }

    public async Task<bool> UnblockAsync(int blockerId, int targetId, CancellationToken token = default)
    {
        var block = await db.Blocks.FirstOrDefaultAsync(b => b.BlockerId == blockerId && b.BlockedId == targetId, token);
        if (block == null) return false;
        db.Blocks.Remove(block);
        await db.SaveChangesAsync(token);
        return true;
    }

    public async Task<List<PostAuthorDto>> ListAsync(int blockerId, CancellationToken token = default)
    {
        var users = await db.Blocks.AsNoTracking()
            .Where(b => b.BlockerId == blockerId && b.Blocked != null && !b.Blocked.IsDeleted)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new PostAuthorDto { Id = b.BlockedId, Name = b.Blocked!.Name, ImagePath = b.Blocked.ImagePath })
            .ToListAsync(token);
        foreach (var user in users) user.ImagePath = blobStorage?.ToPublicUrl(user.ImagePath) ?? user.ImagePath;
        return users;
    }
}
