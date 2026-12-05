using Microsoft.AspNetCore.Http;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Tests;

public sealed class InboxRecommendationTests
{
    [Fact]
    public async Task Inbox_IsPrivate_Sorted_AndClearsOnlyOpenedConversation()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.AddRange(Enumerable.Range(1, 5).Select(id => new User { Id = id, Name = $"User {id}", Role = "User", IsDeleted = id == 5 }));
        var now = DateTime.UtcNow;
        db.ChatMessages.AddRange(
            Message(1, 2, "Ava to Leo", now.AddMinutes(-3)),
            Message(3, 2, "Another unread", now.AddMinutes(-2)),
            Message(2, 1, "Leo reply", now.AddMinutes(-1)),
            Message(1, 4, "Private unrelated thread", now),
            Message(5, 2, "Deleted sender", now));
        // Friends message freely; non-friends start a message request (see MessageRequestTests).
        db.Friends.Add(new Friend { SenderId = 3, ReceiverId = 2, IsAccepted = true });
        await db.SaveChangesAsync();
        var chat = new ChatService(db, new UnavailableBus(), new ChatMessageStore(db));
        var inbox = await chat.GetInboxAsync(2);
        Assert.Equal(2, inbox.UnreadCount);
        Assert.Equal(new[] { 1, 3 }, inbox.Conversations.Select(row => row.UserId));
        Assert.Equal("Leo reply", inbox.Conversations[0].LastMessage.Content);
        Assert.DoesNotContain(inbox.Conversations, row => row.UserId == 4 || row.UserId == 5);
        Assert.Equal(1, await chat.MarkConversationReadAsync(2, 1));
        Assert.Equal(1, (await chat.GetInboxAsync(2)).UnreadCount);
        Assert.Equal(1, (await chat.GetInboxAsync(1)).UnreadCount); // Leo's reply remains unread by Ava.
    }

    [Fact]
    public async Task WorkerFailure_DoesNotLoseMessage_AndRedeliveryDoesNotDuplicate()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.AddRange(new User { Id = 1 }, new User { Id = 2 });
        db.Friends.Add(new Friend { SenderId = 1, ReceiverId = 2, IsAccepted = true });
        await db.SaveChangesAsync();
        var chat = new ChatService(db, new UnavailableBus(), new ChatMessageStore(db));
        var id = Guid.NewGuid();
        await chat.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "hello", ClientMessageId = id });
        await chat.PersistIncomingMessageAsync(new ChatQueueMessage(id, 1, 2, "hello", DateTime.UtcNow));
        Assert.Single(await chat.GetConversationAsync(2, 1, 100));
        Assert.Equal(1, (await chat.GetInboxAsync(2)).UnreadCount);
    }

    [Fact]
    public async Task PeopleSuggestions_ExcludeIneligibleBeforeLimit_AndExplainNetwork()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.AddRange(Enumerable.Range(1, 6).Select(id => new User { Id = id, Role = id == 6 ? "Admin" : "User", IsDeleted = id == 5 }));
        db.Follows.AddRange(new Follow { FollowerId = 1, FollowingId = 2 },
            new Follow { FollowerId = 2, FollowingId = 3 }, new Follow { FollowerId = 4, FollowingId = 1 });
        await db.SaveChangesAsync();
        var suggestions = await new FollowService(db).GetSuggestionsAsync(1, 2);
        Assert.Equal(new[] { 4, 3 }, suggestions.Select(row => row.Id));
        Assert.Equal("Follows you", suggestions[0].RecommendationReason);
        Assert.Equal(1, suggestions[1].MutualCount);
        Assert.Contains("people you follow", suggestions[1].RecommendationReason);
    }

    [Fact]
    public async Task RecommendedPosts_UseFollowsAndAffinity_ExcludeOwnAndInactive_AndPageStably()
    {
        await using var db = TestDbContextFactory.Create();
        db.Users.AddRange(Enumerable.Range(1, 5).Select(id => new User { Id = id, Role = "User", IsDeleted = id == 5 }));
        db.Follows.Add(new Follow { FollowerId = 1, FollowingId = 2 });
        var now = DateTime.UtcNow;
        db.Posts.AddRange(Enumerable.Range(1, 5).Select(id => new SocialMediaPost { Id = id, UserId = id, CreatedAt = now, Descriprion = $"Post {id}" }));
        db.Likes.Add(new Like { UserId = 1, PostId = 3 });
        await db.SaveChangesAsync();
        var service = new SocialMedia(db, new LocalBlobs(), new NoNotifications());
        var page = await service.GetRecommendedAsync(1, 0, 2);
        Assert.Equal(new[] { 2, 3 }, page.Select(post => post.Id));
        Assert.Equal("From someone you follow", page[0].RecommendationReason);
        Assert.Contains("interacted", page[1].RecommendationReason);
        Assert.Equal(4, Assert.Single(await service.GetRecommendedAsync(1, 2, 2)).Id);
    }

    private static ChatMessage Message(int sender, int receiver, string content, DateTime time) =>
        new() { SenderId = sender, ReceiverId = receiver, Content = content, SentAt = time };
    private sealed class UnavailableBus : IServiceBusService
    {
        public Task SendMessageAsync<T>(string queueName, T message, string? messageId = null) => Task.FromException(new IOException("Broker unavailable"));
        public Task<T?> ReceiveMessageAsync<T>(string queueName, TimeSpan? maxWaitTime = null) => Task.FromResult<T?>(default);
    }
    private sealed class LocalBlobs : IBlobStorageService
    {
        public Task<string> UploadAsync(IFormFile file, string containerName) => throw new NotSupportedException();
        public Task DeleteAsync(string blobUrl, string containerName) => Task.CompletedTask;
        public string GetBlobUrl(string containerName, string blobName) => blobName;
        public string? ToPublicUrl(string? blobUrl) => blobUrl;
    }
    private sealed class NoNotifications : INotificationPublisher
    {
        public Task PublishAsync(string type, int actorId, int? recipientId = null, int? postId = null, string? text = null) => Task.CompletedTask;
    }
}
