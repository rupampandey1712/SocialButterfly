using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;
using SocialMediaWeb.Services.Rag;

namespace SocialMediaWeb.Tests;

/// <summary>
/// Private accounts, blocking, message requests and moderation.
/// Cast: 1 Ava (private), 2 Leo (Ava's friend), 3 Mia (follows Ava, not a friend), 4 Admin, 5 Sam.
///
/// Runs on the in-memory provider by default. Set SAFETY_SQL_CONNECTION to a SQL Server login and
/// every test instead runs against a fresh, migrated, throwaway database (named SafetyTest_*), which
/// proves the visibility rules translate to real SQL. Drop SafetyTest_* databases afterwards.
/// </summary>
public sealed partial class SafetyAndPrivacyTests
{
    private static ApplicationDbContext NewContext()
    {
        var connection = Environment.GetEnvironmentVariable("SAFETY_SQL_CONNECTION");
        if (string.IsNullOrEmpty(connection)) return TestDbContextFactory.Create();
        var builder = new SqlConnectionStringBuilder(connection) { InitialCatalog = "SafetyTest_" + Guid.NewGuid().ToString("N") };
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(builder.ConnectionString).AddInterceptors(new IdentityInsertInterceptor()).Options);
        db.Database.Migrate();
        return db;
    }

    /// <summary>Lets the fixtures use fixed IDs on SQL Server identity columns.</summary>
    private sealed partial class IdentityInsertInterceptor : DbCommandInterceptor
    {
        [GeneratedRegex(@"INSERT INTO \[(\w+)\] \(\[Id\]")]
        private static partial Regex ExplicitIdInsert();

        private static void Rewrite(DbCommand command)
        {
            string? previous = null;
            var text = ExplicitIdInsert().Replace(command.CommandText, match =>
            {
                var table = match.Groups[1].Value;
                var prefix = (previous != null ? $"SET IDENTITY_INSERT [{previous}] OFF; " : "") + $"SET IDENTITY_INSERT [{table}] ON; ";
                previous = table;
                return prefix + match.Value;
            });
            command.CommandText = previous == null ? text : text + $"; SET IDENTITY_INSERT [{previous}] OFF;";
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        { Rewrite(command); return result; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Rewrite(command); return ValueTask.FromResult(result); }
        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        { Rewrite(command); return result; }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { Rewrite(command); return ValueTask.FromResult(result); }
    }

    private static ApplicationDbContext Seed()
    {
        var db = NewContext();
        db.Users.AddRange(
            new User { Id = 1, Name = "Ava", Role = "User", IsPrivate = true, PasswordHash = PasswordSecurity.Hash("Test password 123") },
            new User { Id = 2, Name = "Leo", Role = "User" },
            new User { Id = 3, Name = "Mia", Role = "User" },
            new User { Id = 4, Name = "Admin", Role = "Admin", MfaEnabled = true },
            new User { Id = 5, Name = "Sam", Role = "User" });
        db.Friends.Add(new Friend { SenderId = 1, ReceiverId = 2, IsAccepted = true });
        db.Follows.Add(new Follow { FollowerId = 3, FollowingId = 1 });
        db.Posts.AddRange(
            new SocialMediaPost { Id = 10, UserId = 1, Descriprion = "Ava's private post", CreatedAt = DateTime.UtcNow },
            new SocialMediaPost { Id = 20, UserId = 2, Descriprion = "Leo's public post", CreatedAt = DateTime.UtcNow });
        db.Comments.Add(new Comment { Id = 100, PostId = 10, UserId = 2, Text = "Nice", CreatedAt = DateTime.UtcNow });
        db.Stories.Add(new Story { Id = 50, UserId = 1, MediaPath = "s.jpg", CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddHours(1) });
        db.SaveChanges();
        return db;
    }

    private static SocialMedia Posts(ApplicationDbContext db) => new(db, new Blobs(), new NoNotifications());
    private static ChatService Chat(ApplicationDbContext db) => new(db, new NoBus(), new ChatMessageStore(db));
    private static ModerationService Moderation(ApplicationDbContext db) => new(db, Posts(db), new Blobs());

    // ------------------------------------------------------------------ private accounts

    [Fact]
    public async Task AdminWithoutMfa_HasNoAdminVisibility()
    {
        await using var db = Seed();
        db.Users.Single(u => u.Id == 4).MfaEnabled = false;
        await db.SaveChangesAsync();
        var posts = Posts(db);
        Assert.Empty(await posts.GetUserPostsAsync(1, 4));   // private account, not a friend
        Assert.Null(await posts.GetPostAsync(10, 4));
    }

    [Fact]
    public async Task PrivateAccount_PostsStoriesAndComments_AreVisibleToFriendsSelfAndAdminsOnly()
    {
        await using var db = Seed();
        var posts = Posts(db);

        Assert.Contains(await posts.GetUserPostsAsync(1, 1), p => p.Id == 10);   // self
        Assert.Contains(await posts.GetUserPostsAsync(1, 2), p => p.Id == 10);   // friend
        Assert.Empty(await posts.GetUserPostsAsync(1, 3));                        // follower, not friend
        Assert.Empty(await posts.GetUserPostsAsync(1, null));                     // anonymous
        Assert.Contains(await posts.GetUserPostsAsync(1, 4), p => p.Id == 10);   // admin
        Assert.Null(await posts.GetPostAsync(10, 3));
        Assert.DoesNotContain(await posts.GetFeedAsync(3, 0, 50), p => p.Id == 10);
        Assert.DoesNotContain(await posts.GetRecommendedAsync(3, 0, 50), p => p.Id == 10);
        Assert.Contains(await posts.GetFeedAsync(3, 0, 50), p => p.Id == 20);

        Assert.Empty(await new CommentService(db).GetPostCommentsAsync(10, 3));
        Assert.Single(await new CommentService(db).GetPostCommentsAsync(10, 2));
        await Assert.ThrowsAsync<ArgumentException>(() => new CommentService(db).AddCommentAsync(new CreateCommentDto { UserId = 3, PostId = 10, Text = "hi" }));
        Assert.Null(await new LikeService(db).ToggleLikeAsync(10, 3));
        Assert.NotNull(await new LikeService(db).ToggleLikeAsync(10, 2));

        var stories = new StoryService(db, new Blobs());
        Assert.Empty(await stories.GetUserStoriesAsync(1, 3));
        Assert.DoesNotContain(await stories.GetFeedAsync(3), g => g.User.Id == 1); // Mia follows Ava but isn't a friend.
        Assert.Contains(await stories.GetFeedAsync(2), g => g.User.Id == 1);
    }

    [Fact]
    public async Task PrivateAccount_ProfileHeaderStaysVisible_ButConnectionsAndContentAreLocked()
    {
        await using var db = Seed();
        var users = new UserService(db, new ConfigurationBuilder().Build(), new Blobs(), new HttpContextAccessor());

        var stranger = await users.GetProfileAsync(1, 3);
        Assert.Equal("Ava", stranger.Name);
        Assert.True(stranger.IsPrivate);
        Assert.False(stranger.CanViewContent);
        Assert.False(stranger.HasActiveStory);
        Assert.True((await users.GetProfileAsync(1, 2)).CanViewContent);

        var follows = new FollowService(db);
        Assert.Empty(await follows.GetFollowersAsync(1, 3));
        Assert.Single(await follows.GetFollowersAsync(1, 2));
    }

    [Fact]
    public async Task PrivateAccount_NewPostNotifications_ReachFriendsButNotFollowers()
    {
        await using var db = Seed();
        await new NotificationStore(db).ProcessAsync(new NotificationEvent(Guid.NewGuid(), NotificationTypes.PostCreated, 1, null, 10, null, DateTime.UtcNow));
        Assert.Equal(new[] { 2 }, db.Notifications.Select(n => n.RecipientId).ToArray());
    }

    [Fact]
    public async Task AiCorpus_ExcludesPrivateAccounts_HiddenPosts_AndSuspendedAuthors()
    {
        await using var db = Seed();
        db.Posts.Add(new SocialMediaPost { Id = 30, UserId = 5, Descriprion = "Sam's removed post", HiddenAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow });
        db.Users.Add(new User { Id = 6, Name = "Banned", Role = "User", SuspendedAt = DateTime.UtcNow });
        db.Posts.Add(new SocialMediaPost { Id = 40, UserId = 6, Descriprion = "Suspended author", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var documents = await new RagCorpus(db, Options.Create(new RagOptions())).ReadAsync(default);
        Assert.Equal(new[] { 20 }, documents.Select(d => d.PostId).Distinct().ToArray());
    }

    // ------------------------------------------------------------------ blocking

    [Fact]
    public async Task Block_HidesBothMembers_RemovesConnections_AndPreventsContact()
    {
        await using var db = Seed();
        db.Follows.Add(new Follow { FollowerId = 2, FollowingId = 3 });
        await db.SaveChangesAsync();
        var blocks = new BlockService(db);

        await blocks.BlockAsync(2, 1); // Leo blocks his friend Ava.

        Assert.False(db.Friends.Any(f => (f.SenderId == 1 && f.ReceiverId == 2) || (f.SenderId == 2 && f.ReceiverId == 1)));
        Assert.Empty(await Posts(db).GetUserPostsAsync(2, 1));
        Assert.Empty(await Posts(db).GetUserPostsAsync(1, 2));
        var users = new UserService(db, new ConfigurationBuilder().Build(), new Blobs(), new HttpContextAccessor());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => users.GetProfileAsync(2, 1));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => users.GetProfileAsync(1, 2));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => new FollowService(db).ToggleFollowAsync(1, 2));
        await Assert.ThrowsAsync<ArgumentException>(() => new FriendService(db).SendFriendRequest(new FriendDto { SenderId = 1, ReceiverId = 2 }));
        await Assert.ThrowsAsync<ArgumentException>(() => Chat(db).QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "hi" }));
        Assert.DoesNotContain(await new FollowService(db).GetPeopleAsync(1, null, 50), p => p.Id == 2);
        Assert.Single(await blocks.ListAsync(2));

        Assert.True(await blocks.UnblockAsync(2, 1));
        Assert.Contains(await Posts(db).GetUserPostsAsync(2, 1), p => p.Id == 20);
        Assert.Empty(await blocks.ListAsync(2));
    }

    // ------------------------------------------------------------------ message requests

    [Fact]
    public async Task NonFriendMessage_IsARequest_RecipientSeesWhoButNotWhat_UntilAccepted()
    {
        await using var db = Seed();
        var chat = Chat(db);

        await chat.QueueMessageAsync(3, new SendChatMessageDto { ReceiverId = 2, Content = "Hi Leo, it's Mia" });

        var inbox = await chat.GetInboxAsync(2);
        Assert.Empty(inbox.Conversations);
        Assert.Equal(0, inbox.UnreadCount);
        var request = Assert.Single(inbox.Requests);
        Assert.Equal(3, request.UserId);
        Assert.Equal("", request.LastMessage.Content);              // content withheld
        Assert.Equal(ChatStates.RequestReceived, (await chat.GetConversationStateAsync(2, 3)).State);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => chat.GetConversationAsync(2, 3, 50));
        Assert.Equal(0, await chat.MarkConversationReadAsync(2, 3));
        Assert.Equal(ChatStates.RequestSent, Assert.Single((await chat.GetInboxAsync(3)).Conversations).State);
        Assert.Single(await chat.GetConversationAsync(3, 2, 50)); // The sender sees their own message.

        await chat.RespondToRequestAsync(2, 3, accept: true);

        Assert.Equal("Hi Leo, it's Mia", Assert.Single(await chat.GetConversationAsync(2, 3, 50)).Content);
        Assert.Equal(1, (await chat.GetInboxAsync(2)).UnreadCount);
        Assert.Equal(ChatStates.Open, (await chat.GetConversationStateAsync(3, 2)).State);
    }

    [Fact]
    public async Task DeclinedRequest_StopsFurtherMessages_AndReplyingAcceptsARequest()
    {
        await using var db = Seed();
        var chat = Chat(db);
        await chat.QueueMessageAsync(3, new SendChatMessageDto { ReceiverId = 2, Content = "Hello?" });
        await chat.RespondToRequestAsync(2, 3, accept: false);

        Assert.Empty((await chat.GetInboxAsync(2)).Requests);
        Assert.Equal(ChatStates.Declined, (await chat.GetConversationStateAsync(3, 2)).State);
        await Assert.ThrowsAsync<ArgumentException>(() => chat.QueueMessageAsync(3, new SendChatMessageDto { ReceiverId = 2, Content = "again" }));

        // Sam asks Mia; Mia replies, which accepts.
        await chat.QueueMessageAsync(5, new SendChatMessageDto { ReceiverId = 3, Content = "Hey Mia" });
        await chat.QueueMessageAsync(3, new SendChatMessageDto { ReceiverId = 5, Content = "Hi Sam" });
        Assert.Equal(2, (await chat.GetConversationAsync(3, 5, 50)).Count);
        Assert.Equal(ChatStates.Open, (await chat.GetConversationStateAsync(5, 3)).State);
    }

    [Fact]
    public async Task Friends_AndExistingTwoWayConversations_AreOpenWithoutARequest()
    {
        await using var db = Seed();
        db.ChatMessages.AddRange(
            new ChatMessage { SenderId = 3, ReceiverId = 5, Content = "old hi", SentAt = DateTime.UtcNow.AddDays(-2) },
            new ChatMessage { SenderId = 5, ReceiverId = 3, Content = "old reply", SentAt = DateTime.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        var chat = Chat(db);

        await chat.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "friend message" });
        Assert.Single(await chat.GetConversationAsync(2, 1, 50));
        Assert.Equal(2, (await chat.GetConversationAsync(5, 3, 50)).Count);
        Assert.False(db.MessageRequests.Any());
    }

    // ------------------------------------------------------------------ reports and moderation

    [Fact]
    public async Task Reports_RequireVisibleContent_RejectSelfReports_AndAreIdempotent()
    {
        await using var db = Seed();
        var moderation = Moderation(db);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => moderation.CreateReportAsync(3,
            new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 10, Reason = "Spam" })); // private, not visible to Mia
        await Assert.ThrowsAsync<ArgumentException>(() => moderation.CreateReportAsync(2,
            new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 20, Reason = "Spam" })); // own post
        await Assert.ThrowsAsync<ArgumentException>(() => moderation.CreateReportAsync(3,
            new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 20, Reason = "Not a reason" }));

        var first = await moderation.CreateReportAsync(3, new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 20, Reason = "Spam", Details = "Ad links" });
        var again = await moderation.CreateReportAsync(3, new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 20, Reason = "Spam" });
        Assert.Equal(first, again);
        var report = db.Reports.Single();
        Assert.Equal(2, report.TargetUserId);
        Assert.Equal("Leo's public post", report.ContentSnapshot);

        // A blocked account can still be reported.
        await new BlockService(db).BlockAsync(3, 5);
        Assert.True(await moderation.CreateReportAsync(3, new CreateReportDto { TargetType = ReportTargets.User, TargetId = 5, Reason = "Harassment" }) > 0);
    }

    [Fact]
    public async Task ResolvingAReport_RemovesContentForMembers_KeepsItForAdmins_AndIsAudited()
    {
        await using var db = Seed();
        var moderation = Moderation(db);
        var reportId = await moderation.CreateReportAsync(3, new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 20, Reason = "Hate" });
        await moderation.CreateReportAsync(5, new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 20, Reason = "Hate" });

        var resolved = await moderation.ResolveReportAsync(4, reportId, new ResolveReportDto { Action = ReportActions.RemoveContent, Note = "Hate speech" });

        Assert.Equal(ReportStatus.Actioned, resolved.Status);
        Assert.True(resolved.ContentRemoved);
        var evidence = Assert.Single(db.RetainedRecords.Where(r => r.Kind == ReportTargets.Post && r.SourceId == 20));
        Assert.Contains("Descriprion", evidence.Payload);
        Assert.InRange(evidence.ExpiresAt!.Value, DateTime.UtcNow.AddDays(180).AddMinutes(-1), DateTime.UtcNow.AddDays(180));
        Assert.All(db.Reports, r => Assert.Equal(ReportStatus.Actioned, r.Status)); // duplicate report closed too
        Assert.Null(await Posts(db).GetPostAsync(20, 3));
        Assert.Null(await Posts(db).GetPostAsync(20, 2));  // the author doesn't see it either
        Assert.True((await Posts(db).GetPostAsync(20, 4))!.IsHidden);
        Assert.Contains(db.ModerationActions, a => a.Action == "RemovePost" && a.TargetId == 20 && a.ModeratorId == 4 && a.ReportId == reportId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => moderation.ResolveReportAsync(4, reportId, new ResolveReportDto { Action = ReportActions.Dismiss }));

        await moderation.SetPostHiddenAsync(4, 20, hidden: false, "Appeal upheld");
        Assert.NotNull(await Posts(db).GetPostAsync(20, 3));
    }

    [Fact]
    public async Task ReportedMessage_CanBeDeleted_AndOnlyTheRecipientCanReportIt()
    {
        await using var db = Seed();
        db.ChatMessages.Add(new ChatMessage { Id = 77, SenderId = 5, ReceiverId = 3, Content = "threat" });
        await db.SaveChangesAsync();
        var moderation = Moderation(db);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => moderation.CreateReportAsync(2, new CreateReportDto { TargetType = ReportTargets.Message, TargetId = 77, Reason = "Harassment" }));
        var id = await moderation.CreateReportAsync(3, new CreateReportDto { TargetType = ReportTargets.Message, TargetId = 77, Reason = "Harassment" });

        await moderation.ResolveReportAsync(4, id, new ResolveReportDto { Action = ReportActions.RemoveAndSuspend });

        Assert.False(db.ChatMessages.Any(m => m.Id == 77));
        Assert.NotNull(db.Users.Single(u => u.Id == 5).SuspendedAt);
        Assert.Equal("threat", db.Reports.Single().ContentSnapshot); // evidence kept
    }

    [Fact]
    public async Task Suspension_BlocksSignIn_RevokesSessions_HidesContent_AndCanBeReversed()
    {
        await using var db = Seed();
        var moderation = Moderation(db);
        var before = db.Users.Single(u => u.Id == 2).SessionVersion;

        await moderation.SuspendAsync(4, 2, "Spam campaign");

        var leo = db.Users.Single(u => u.Id == 2);
        Assert.Equal(before + 1, leo.SessionVersion);
        var users = new UserService(db, new ConfigurationBuilder().Build(), new Blobs(), new HttpContextAccessor());
        Assert.Contains("suspended", Assert.Throws<ArgumentException>(() => users.ToLoginResponse(leo)).Message);
        Assert.Empty(await Posts(db).GetUserPostsAsync(2, 3));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => users.GetProfileAsync(2, 3));
        await Assert.ThrowsAsync<ArgumentException>(() => Chat(db).QueueMessageAsync(3, new SendChatMessageDto { ReceiverId = 2, Content = "hi" }));
        Assert.Contains(await Posts(db).GetUserPostsAsync(2, 4), p => p.Id == 20); // admins still see it

        await Assert.ThrowsAsync<InvalidOperationException>(() => moderation.SuspendAsync(4, 4, "self"));
        db.Users.Add(new User { Id = 9, Name = "Other admin", Role = "Admin", MfaEnabled = true });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => moderation.SuspendAsync(4, 9, "no"));

        await moderation.UnsuspendAsync(4, 2, "Reviewed");
        Assert.Null(db.Users.Single(u => u.Id == 2).SuspendedAt);
        Assert.Contains(await Posts(db).GetUserPostsAsync(2, 3), p => p.Id == 20);
        Assert.Equal(new[] { "Suspend", "Unsuspend" }, db.ModerationActions.OrderBy(a => a.Id).Select(a => a.Action).ToArray());
    }

    [Fact]
    public async Task AdminAccountView_IncludesPrivatePostsContactDetailsAndReports()
    {
        await using var db = Seed();
        db.Users.Single(u => u.Id == 1).Email = "ava@example.test";
        await db.SaveChangesAsync();
        await Moderation(db).CreateReportAsync(5, new CreateReportDto { TargetType = ReportTargets.User, TargetId = 1, Reason = "Impersonation" });

        var detail = await Moderation(db).GetUserAsync(4, 1);

        Assert.Equal("ava@example.test", detail.Email);
        Assert.True(detail.IsPrivate);
        Assert.Contains(detail.Posts, p => p.Id == 10);
        Assert.Single(detail.ReportsAgainst);
        var list = await Moderation(db).ListUsersAsync(null, "reported", 0, 50);
        Assert.Equal(1, Assert.Single(list).Id);
    }

    [Fact]
    public async Task AccountDeletion_RemovesBlocksAndRequestsButKeepsOpenComplaints()
    {
        await using var db = Seed();
        await new BlockService(db).BlockAsync(1, 5);
        await Chat(db).QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 3, Content = "hi" });
        await Moderation(db).CreateReportAsync(1, new CreateReportDto { TargetType = ReportTargets.Post, TargetId = 20, Reason = "Spam" });

        await new AccountPrivacyService(db).DeleteAsync(1, new PrivacyPasswordDto { Password = "Test password 123", Confirmation = "DELETE" });

        Assert.False(db.Blocks.Any());
        Assert.False(db.MessageRequests.Any());
        Assert.Equal(ReportStatus.Open, Assert.Single(db.Reports).Status);
    }

    private sealed class Blobs : IBlobStorageService
    {
        public Task<string> UploadAsync(IFormFile file, string containerName) => throw new NotSupportedException();
        public Task<string> UploadBytesAsync(byte[] content, string fileName, string containerName) => throw new NotSupportedException();
        public Task DeleteAsync(string blobUrl, string containerName) => Task.CompletedTask;
        public string GetBlobUrl(string containerName, string blobName) => blobName;
        public string? ToPublicUrl(string? blobUrl) => blobUrl;
    }

    private sealed class NoNotifications : INotificationPublisher
    {
        public Task PublishAsync(string type, int actorId, int? recipientId = null, int? postId = null, string? text = null) => Task.CompletedTask;
    }

    private sealed class NoBus : IServiceBusService
    {
        public Task SendMessageAsync<T>(string queueName, T message, string? messageId = null) => Task.CompletedTask;
        public Task<T?> ReceiveMessageAsync<T>(string queueName, TimeSpan? maxWaitTime = null) => Task.FromResult(default(T));
    }
}
