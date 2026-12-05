using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes
{
    public class FollowService : IFollowService
    {
        private readonly ApplicationDbContext _context;
        private readonly IBlobStorageService? _blobStorage;
        private readonly INotificationPublisher? _notifications;

        public FollowService(
            ApplicationDbContext context,
            IBlobStorageService? blobStorage = null,
            INotificationPublisher? notifications = null)
        {
            _context = context;
            _blobStorage = blobStorage;
            _notifications = notifications;
        }

        public async Task<FollowResultDto> ToggleFollowAsync(int followerId, int targetId)
        {
            if (followerId == targetId)
            {
                throw new ArgumentException("You can't follow yourself.");
            }

            var activeUsers = await _context.Users.CountAsync(u => (u.Id == followerId || u.Id == targetId) && !u.IsDeleted && u.SuspendedAt == null);
            if (activeUsers != 2 || await Audience.IsBlockedAsync(_context, followerId, targetId))
            {
                throw new KeyNotFoundException("User cannot be found");
            }

            var existing = await _context.Follows.FirstOrDefaultAsync(f => f.FollowerId == followerId && f.FollowingId == targetId);
            if (existing != null)
            {
                _context.Follows.Remove(existing);
            }
            else
            {
                _context.Follows.Add(new Follow { FollowerId = followerId, FollowingId = targetId });
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // A double-click raced us to the same unique (follower, following) row; the end state is the same.
                _context.ChangeTracker.Clear();
            }

            var isFollowing = existing == null;
            if (isFollowing && _notifications != null)
            {
                await _notifications.PublishAsync(NotificationTypes.UserFollowed, followerId, targetId);
            }

            return new FollowResultDto
            {
                IsFollowing = isFollowing,
                FollowersCount = await _context.Follows.CountAsync(f => f.FollowingId == targetId)
            };
        }

        public async Task<List<UserListItemDto>> GetFollowersAsync(int userId, int? viewerId)
        {
            // A private account's connections are visible to friends only.
            if (!await Audience.CanSeeContentOfAsync(_context, userId, viewerId)) return [];
            var users = _context.Follows
                .Where(f => f.FollowingId == userId)
                .OrderByDescending(f => f.CreatedAt)
                .Select(f => f.Follower!);
            return await ToListItemsAsync(users, viewerId);
        }

        public async Task<List<UserListItemDto>> GetFollowingAsync(int userId, int? viewerId)
        {
            if (!await Audience.CanSeeContentOfAsync(_context, userId, viewerId)) return [];
            var users = _context.Follows
                .Where(f => f.FollowerId == userId)
                .OrderByDescending(f => f.CreatedAt)
                .Select(f => f.Following!);
            return await ToListItemsAsync(users, viewerId);
        }

        public Task<List<UserListItemDto>> GetPeopleAsync(int? viewerId, string? query, int take)
        {
            var users = _context.Users.Where(u => u.Role != "Admin");
            if (!string.IsNullOrWhiteSpace(query))
            {
                var pattern = SearchText.Contains(query.Trim().TrimStart('@'));
                users = users.Where(u =>
                    (u.Name != null && EF.Functions.Like(u.Name, pattern)) ||
                    (u.Username != null && EF.Functions.Like(u.Username, pattern)) ||
                    (u.Information != null && EF.Functions.Like(u.Information, pattern)));
            }

            // Most-followed first, then newest members.
            users = users
                .OrderByDescending(u => _context.Follows.Count(f => f.FollowingId == u.Id))
                .ThenByDescending(u => u.Id)
                .Take(Math.Clamp(take, 1, 100));
            return ToListItemsAsync(users, viewerId);
        }

        public async Task<List<UserListItemDto>> GetSuggestionsAsync(int viewerId, int take)
        {
            if (await _context.Users.AnyAsync(u => u.Id == viewerId && u.Dob != default && u.Dob > DateTime.UtcNow.Date.AddYears(-18)))
                return []; // No behavioural or network-based recommendation profiling of minors.
            var users = _context.Users
                .Where(u => !u.IsDeleted && u.Id != viewerId && u.Role != "Admin" &&
                            !_context.Follows.Any(f => f.FollowerId == viewerId && f.FollowingId == u.Id))
                // People who follow you or are followed by people you follow come first.
                .OrderByDescending(u => _context.Follows.Count(f => f.FollowerId == u.Id && f.FollowingId == viewerId) * 3 +
                                        _context.Follows.Count(f => f.FollowingId == u.Id &&
                                            _context.Follows.Any(mine => mine.FollowerId == viewerId && mine.FollowingId == f.FollowerId)))
                .ThenByDescending(u => _context.Follows.Count(f => f.FollowingId == u.Id))
                .ThenByDescending(u => u.Id)
                .Take(Math.Clamp(take, 1, 30));
            var items = await ToListItemsAsync(users, viewerId);
            var ids = items.Select(item => item.Id).ToList();
            var mutuals = await _context.Follows.Where(f => ids.Contains(f.FollowingId) && f.Follower != null && !f.Follower.IsDeleted &&
                _context.Follows.Any(mine => mine.FollowerId == viewerId && mine.FollowingId == f.FollowerId))
                .GroupBy(f => f.FollowingId).Select(group => new { Id = group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Id, row => row.Count);
            foreach (var item in items)
            {
                item.MutualCount = mutuals.GetValueOrDefault(item.Id);
                item.RecommendationReason = item.FollowsYou ? "Follows you" : item.MutualCount > 0 ? $"Followed by {item.MutualCount} people you follow" : "Popular in the community";
            }
            return items;
        }

        private async Task<List<UserListItemDto>> ToListItemsAsync(IQueryable<User> users, int? viewerId)
        {
            var items = await users
                .VisibleTo(_context, viewerId) // excludes deleted, suspended and blocked members
                .Select(u => new UserListItemDto
                {
                    Id = u.Id,
                    Name = u.Name,
                    Username = u.Username,
                    ImagePath = u.ImagePath,
                    Information = u.Information,
                    IsSelf = viewerId == u.Id,
                    IsFollowing = viewerId != null && _context.Follows.Any(f => f.FollowerId == viewerId && f.FollowingId == u.Id),
                    FollowsYou = viewerId != null && _context.Follows.Any(f => f.FollowerId == u.Id && f.FollowingId == viewerId),
                    FollowersCount = _context.Follows.Count(f => f.FollowingId == u.Id)
                })
                .AsNoTracking()
                .ToListAsync();

            if (_blobStorage != null)
            {
                foreach (var item in items)
                {
                    item.ImagePath = _blobStorage.ToPublicUrl(item.ImagePath);
                }
            }

            return items;
        }
    }
}
