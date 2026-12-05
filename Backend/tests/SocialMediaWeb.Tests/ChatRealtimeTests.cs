using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Hubs;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Tests;

/// <summary>What ChatService pushes, and when, without a running server.</summary>
public sealed class ChatNotificationTests
{
    [Fact]
    public async Task OpenConversation_PushesTheSavedMessageWithItsDatabaseId()
    {
        await using var context = TestDbContextFactory.Create();
        Seed(context, friends: true);
        var notifier = new RecordingNotifier();
        var service = new ChatService(context, new RealtimeTestBus(), new ChatMessageStore(context), notifier: notifier);

        var queued = await service.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "  Hi there  " });

        var (message, receiverCanRead) = Assert.Single(notifier.Created);
        Assert.True(receiverCanRead);
        Assert.Equal(queued.MessageId, message.MessageId);
        Assert.Equal(context.ChatMessages.Single().Id, message.Id);
        Assert.Equal("Hi there", message.Content);
    }

    [Fact]
    public async Task MessageRequest_DoesNotRevealContentToTheRecipient_UntilAccepted()
    {
        await using var context = TestDbContextFactory.Create();
        Seed(context, friends: false);
        var notifier = new RecordingNotifier();
        var service = new ChatService(context, new RealtimeTestBus(), new ChatMessageStore(context), notifier: notifier);

        await service.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "First contact" });
        Assert.False(Assert.Single(notifier.Created).ReceiverCanRead);

        await service.RespondToRequestAsync(2, 1, accept: true);
        Assert.Equal((2, 1), Assert.Single(notifier.Changed));

        await service.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "Thanks for accepting" });
        Assert.True(notifier.Created[1].ReceiverCanRead);
    }

    [Fact]
    public async Task ReplyingToARequest_AcceptsIt_AndTheReplyIsReadable()
    {
        await using var context = TestDbContextFactory.Create();
        Seed(context, friends: false);
        var notifier = new RecordingNotifier();
        var service = new ChatService(context, new RealtimeTestBus(), new ChatMessageStore(context), notifier: notifier);

        await service.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "Hello?" });
        await service.QueueMessageAsync(2, new SendChatMessageDto { ReceiverId = 1, Content = "Hi!" });

        Assert.True(notifier.Created[1].ReceiverCanRead);
        Assert.Contains((2, 1), notifier.Changed);
    }

    [Fact]
    public async Task MarkingRead_SendsAReceiptToTheSender_OnlyWhenSomethingChanged()
    {
        await using var context = TestDbContextFactory.Create();
        Seed(context, friends: true);
        var notifier = new RecordingNotifier();
        var service = new ChatService(context, new RealtimeTestBus(), new ChatMessageStore(context), notifier: notifier);
        await service.QueueMessageAsync(1, new SendChatMessageDto { ReceiverId = 2, Content = "Read me" });

        await service.MarkConversationReadAsync(2, 1);
        await service.MarkConversationReadAsync(2, 1);

        Assert.Equal((2, 1), Assert.Single(notifier.Read));
    }

    private static void Seed(ApplicationDbContext context, bool friends)
    {
        context.Users.AddRange(
            new User { Id = 1, Email = "one@test.com", Role = "User" },
            new User { Id = 2, Email = "two@test.com", Role = "User" });
        if (friends) context.Friends.Add(new Friend { SenderId = 1, ReceiverId = 2, IsAccepted = true });
        context.SaveChanges();
    }

    private sealed class RecordingNotifier : IChatNotifier
    {
        public List<(ChatMessageDto Message, bool ReceiverCanRead)> Created { get; } = [];
        public List<(int Reader, int Sender)> Read { get; } = [];
        public List<(int User, int Other)> Changed { get; } = [];

        public Task MessageCreatedAsync(ChatMessageDto message, bool receiverCanRead, CancellationToken cancellationToken = default)
        { Created.Add((message, receiverCanRead)); return Task.CompletedTask; }

        public Task MessagesReadAsync(int readerId, int senderId, CancellationToken cancellationToken = default)
        { Read.Add((readerId, senderId)); return Task.CompletedTask; }

        public Task ConversationChangedAsync(int userId, int otherUserId, CancellationToken cancellationToken = default)
        { Changed.Add((userId, otherUserId)); return Task.CompletedTask; }
    }
}

/// <summary>The real hub over the real middleware pipeline: auth, CSRF origin checks and delivery.</summary>
public sealed class ChatHubTests
{
    [Fact]
    public async Task PostedMessage_IsPushedToTheReceiversConnection_AndNotToStrangers()
    {
        await using var host = new ChatHost();
        await using var receiver = await host.ConnectAsync(userId: 2);
        await using var stranger = await host.ConnectAsync(userId: 3);
        var received = new TaskCompletionSource<ChatMessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inboxChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var strangerSaw = false;
        receiver.On<ChatMessageDto>(nameof(IChatClient.MessageCreated), message => received.TrySetResult(message));
        receiver.On(nameof(IChatClient.InboxChanged), () => inboxChanged.TrySetResult());
        stranger.On<ChatMessageDto>(nameof(IChatClient.MessageCreated), _ => strangerSaw = true);

        using var sender = host.ClientFor(userId: 1);
        var response = await sender.PostAsJsonAsync("/api/Chat", new { receiverId = 2, content = "Live hello" });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Live hello", message.Content);
        Assert.Equal(1, message.SenderId);
        Assert.True(message.Id > 0);
        await inboxChanged.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(strangerSaw);
    }

    [Fact]
    public async Task Negotiate_RequiresAuthentication_AndRejectsOtherSites()
    {
        await using var host = new ChatHost();
        using var anonymous = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        // Without credentials the CSRF check stops the POST first; a bad token reaches authentication.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await anonymous.PostAsync($"{ChatHub.Path}/negotiate?negotiateVersion=1", null)).StatusCode);
        anonymous.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsync($"{ChatHub.Path}/negotiate?negotiateVersion=1", null)).StatusCode);

        using var crossSite = host.ClientFor(userId: 2);
        crossSite.DefaultRequestHeaders.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await crossSite.PostAsync($"{ChatHub.Path}/negotiate?negotiateVersion=1", null)).StatusCode);
    }

    [Fact]
    public async Task WebSocketFromAnotherSite_IsClosedBeforeItReceivesAnything()
    {
        await using var host = new ChatHost();
        var client = host.Server.CreateWebSocketClient();
        client.ConfigureRequest = request =>
        {
            request.Headers.Authorization = $"Bearer {ChatHost.Token(2)}";
            request.Headers.Origin = "https://evil.example";
        };
        using var socket = await client.ConnectAsync(new Uri($"wss://localhost{ChatHub.Path}"), CancellationToken.None);
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"),
            WebSocketMessageType.Text, true, CancellationToken.None);

        var buffer = new byte[4096];
        var closed = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!closed)
        {
            var result = await socket.ReceiveAsync(buffer, timeout.Token);
            closed = result.MessageType == WebSocketMessageType.Close;
            // The handshake response is allowed; a server-initiated close must follow it.
        }
        Assert.True(closed);
    }

    private sealed class ChatHost : WebApplicationFactory<Program>
    {
        private const string Key = "test-only-chat-hub-signing-key-at-least-32-characters";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWT:Secret"] = Key, ["JWT:ValidIssuer"] = "chat-tests", ["JWT:ValidAudience"] = "chat-tests",
                ["Admin:Email"] = "", ["Database:ApplyMigrations"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
                using (var seed = new ApplicationDbContext(options))
                {
                    seed.Users.AddRange(
                        new User { Id = 1, Email = "one@test.com", EmailConfirmed = true },
                        new User { Id = 2, Email = "two@test.com", EmailConfirmed = true },
                        new User { Id = 3, Email = "three@test.com", EmailConfirmed = true });
                    seed.Friends.Add(new Friend { SenderId = 1, ReceiverId = 2, IsAccepted = true });
                    seed.SaveChanges();
                }
                services.RemoveAll<ApplicationDbContext>();
                services.AddScoped(_ => new ApplicationDbContext(options));
                services.RemoveAll<IServiceBusService>();
                services.AddScoped<IServiceBusService, RealtimeTestBus>();
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
            });
        }

        public HttpClient ClientFor(int userId)
        {
            var client = CreateClient(new() { BaseAddress = new Uri("https://localhost") });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId));
            return client;
        }

        public async Task<HubConnection> ConnectAsync(int userId)
        {
            var connection = new HubConnectionBuilder()
                .WithUrl($"https://localhost{ChatHub.Path}", options =>
                {
                    options.Transports = HttpTransportType.LongPolling;
                    options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                    options.Headers["Authorization"] = $"Bearer {Token(userId)}";
                })
                .Build();
            await connection.StartAsync();
            return connection;
        }

        public static string Token(int userId) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            "chat-tests", "chat-tests",
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, "User"), new Claim("session_version", "0")],
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256)));
    }
}

internal sealed class RealtimeTestBus : IServiceBusService
{
    public Task SendMessageAsync<T>(string queueName, T message, string? messageId = null) => Task.CompletedTask;
    public Task<T?> ReceiveMessageAsync<T>(string queueName, TimeSpan? maxWaitTime = null) => Task.FromResult<T?>(default);
}
