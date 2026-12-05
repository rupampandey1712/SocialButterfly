using Microsoft.AspNetCore.Http;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Tests;

public sealed class AttachmentTests
{
    private static readonly byte[] Gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

    [Fact]
    public async Task LibraryGifComment_PersistsOnlyGifId_AndRoundTripsWithoutTextOrUpload()
    {
        await using var db = Seed();
        db.Posts.Add(new SocialMediaPost { Id = 1, UserId = 2, Descriprion = "A post" });
        await db.SaveChangesAsync();
        var service = new CommentService(db);
        var created = await service.AddCommentAsync(new CreateCommentDto { UserId = 1, PostId = 1, GifId = "xT4uQulxzV39haRFjG" });
        Assert.Equal("xT4uQulxzV39haRFjG", created.GifId);
        Assert.Null(created.Attachment);
        Assert.Equal(created.GifId, Assert.Single(await service.GetPostCommentsAsync(1, null)).GifId);
        Assert.Empty(db.MediaAttachments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://example.com/a.gif")]
    [InlineData("../hello")]
    [InlineData("valid\n")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyz")]
    public async Task LibraryGifComment_RejectsInvalidIdsBeforeWriting(string id)
    {
        await using var db = Seed();
        await Assert.ThrowsAsync<ArgumentException>(() => new CommentService(db).AddCommentAsync(new CreateCommentDto { UserId = 1, PostId = 1, GifId = id }));
        Assert.Empty(db.Comments);
    }

    [Fact]
    public async Task LibraryGifComment_CannotAlsoAttachAFile()
    {
        await using var db = Seed();
        await Assert.ThrowsAsync<ArgumentException>(() => new CommentService(db).AddCommentAsync(new CreateCommentDto { UserId = 1, PostId = 1, GifId = "validId", AttachmentId = Guid.NewGuid() }));
        Assert.Empty(db.Comments);
    }

    [Fact]
    public async Task GifMessage_IsPrivate_PlayableInInbox_AndIdempotent()
    {
        await using var db = Seed();
        var files = new MemoryFiles();
        var media = new AttachmentService(db, files);
        var asset = await media.UploadAsync(1, File("hello.gif", "image/gif", Gif), default);
        Assert.Equal("gif", asset.Type);
        Assert.StartsWith("/api/Media/", asset.Url);
        Assert.Null(await media.OpenAsync(asset.Id, 2, default));
        // Friends message freely; non-friends start a message request (see MessageRequestTests).
        db.Friends.Add(new Friend { SenderId = 1, ReceiverId = 2, IsAccepted = true });
        await db.SaveChangesAsync();
        var chat = new ChatService(db, new OfflineBus(), new ChatMessageStore(db));
        var request = new SendChatMessageDto { ReceiverId = 2, AttachmentId = asset.Id, ClientMessageId = Guid.NewGuid() };
        await chat.QueueMessageAsync(1, request);
        await chat.QueueMessageAsync(1, request);
        var message = Assert.Single(await chat.GetConversationAsync(2, 1, 50));
        Assert.Equal(asset.Id, message.Attachment?.Id);
        Assert.Equal("", message.Content);
        Assert.Equal(asset.Id, Assert.Single((await chat.GetInboxAsync(2)).Conversations).LastMessage.Attachment?.Id);
        var read = await media.OpenAsync(asset.Id, 2, default);
        Assert.NotNull(read);
        Assert.Equal("image/gif", read.Value.ContentType);
        await using (var stream = read.Value.Stream) { Assert.True(stream.CanSeek); Assert.Equal(Gif.Length, stream.Length); }
        Assert.Null(await media.OpenAsync(asset.Id, 3, default));
        Assert.False(await media.DeleteUnusedAsync(asset.Id, 1, default));
        Assert.Equal(1, (await chat.GetInboxAsync(2)).UnreadCount);
    }

    [Fact]
    public async Task OtherUsers_CannotAttachOrDeleteYourUpload_AndReusedMessageIdsCannotChangePayload()
    {
        await using var db = Seed();
        var media = new AttachmentService(db, new MemoryFiles());
        var asset = await media.UploadAsync(1, File("hello.gif", "image/gif", Gif), default);
        var chat = new ChatService(db, new OfflineBus(), new ChatMessageStore(db));
        await Assert.ThrowsAsync<ArgumentException>(() => chat.QueueMessageAsync(2, new SendChatMessageDto { ReceiverId = 1, AttachmentId = asset.Id }));
        Assert.False(await media.DeleteUnusedAsync(asset.Id, 2, default));
        var id = Guid.NewGuid();
        await chat.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "hello", ClientMessageId = id });
        await Assert.ThrowsAsync<ArgumentException>(() => chat.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, AttachmentId = asset.Id, ClientMessageId = id }));
    }

    [Fact]
    public async Task AttachmentOnlyComment_RoundTrips_AndMayBeReadByPostReaders()
    {
        await using var db = Seed();
        db.Posts.Add(new SocialMediaPost { Id = 1, UserId = 2, Descriprion = "A post" });
        await db.SaveChangesAsync();
        var media = new AttachmentService(db, new MemoryFiles());
        var asset = await media.UploadAsync(1, File("hello.gif", "image/gif", Gif), default);
        var comments = new CommentService(db);
        var created = await comments.AddCommentAsync(new CreateCommentDto { UserId = 1, PostId = 1, AttachmentId = asset.Id });
        Assert.Equal(asset.Id, created.Attachment?.Id);
        Assert.Equal(asset.Id, Assert.Single(await comments.GetPostCommentsAsync(1, null)).Attachment?.Id);
        var read = await media.OpenAsync(asset.Id, 3, default);
        Assert.NotNull(read);
        await read.Value.Stream.DisposeAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => comments.AddCommentAsync(new CreateCommentDto { UserId = 2, PostId = 1, AttachmentId = asset.Id }));
    }

    [Theory]
    [InlineData("test.gif", "image/gif", "GIF89a12345678", "gif")]
    [InlineData("test.wav", "audio/wav", "RIFF1234WAVE1234", "audio")]
    [InlineData("test.mp4", "video/mp4", "1234ftypisom1234", "video")]
    [InlineData("test.mp3", "audio/mpeg", "ID31234567890", "audio")]
    public async Task RecognizesSupportedSignatureFamilies(string name, string mime, string header, string type)
    {
        var result = await AttachmentService.ValidateAsync(File(name, mime, System.Text.Encoding.ASCII.GetBytes(header)));
        Assert.Equal(type, result.Type);
    }

    [Fact]
    public async Task RejectsDisguisedHtml_UnsupportedTypes_AndOversizedFiles_WithoutUploading()
    {
        await using var db = Seed(); var files = new MemoryFiles(); var media = new AttachmentService(db, files);
        await Assert.ThrowsAsync<ArgumentException>(() => media.UploadAsync(1, File("fake.gif", "image/gif", "<script>alert(1)</script>"u8.ToArray()), default));
        await Assert.ThrowsAsync<ArgumentException>(() => media.UploadAsync(1, File("bad.svg", "image/svg+xml", "<svg></svg>"u8.ToArray()), default));
        var huge = new FormFile(Stream.Null, 0, AttachmentService.MaximumBytes + 1, "file", "huge.gif") { Headers = new HeaderDictionary(), ContentType = "image/gif" };
        await Assert.ThrowsAsync<ArgumentException>(() => media.UploadAsync(1, huge, default));
        Assert.Empty(files.Data);
    }

    private static ApplicationDbContext Seed()
    {
        var db = TestDbContextFactory.Create();
        db.Users.AddRange(Enumerable.Range(1, 3).Select(id => new User { Id = id, Name = $"User {id}", Role = "User" })); db.SaveChanges(); return db;
    }
    private static IFormFile File(string name, string type, byte[] data) => new FormFile(new MemoryStream(data), 0, data.Length, "file", name) { Headers = new HeaderDictionary(), ContentType = type };
    private sealed class MemoryFiles : IAttachmentFiles
    {
        public Dictionary<string, byte[]> Data { get; } = [];
        public async Task UploadAsync(string key, IFormFile file, string contentType, CancellationToken token) { await using var source = file.OpenReadStream(); using var target = new MemoryStream(); await source.CopyToAsync(target, token); Data[key] = target.ToArray(); }
        public Task<Stream> OpenReadAsync(string key, CancellationToken token) => Task.FromResult<Stream>(new MemoryStream(Data[key], writable: false));
        public Task DeleteAsync(string key, CancellationToken token) { Data.Remove(key); return Task.CompletedTask; }
    }
    private sealed class OfflineBus : IServiceBusService
    {
        public Task SendMessageAsync<T>(string queueName, T message, string? messageId = null) => Task.FromException(new IOException("offline"));
        public Task<T?> ReceiveMessageAsync<T>(string queueName, TimeSpan? maxWaitTime = null) => Task.FromResult<T?>(default);
    }
}
