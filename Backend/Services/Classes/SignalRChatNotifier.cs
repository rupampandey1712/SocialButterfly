using Microsoft.AspNetCore.SignalR;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Hubs;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

public sealed class SignalRChatNotifier : IChatNotifier
{
    private readonly IHubContext<ChatHub, IChatClient> _hub;
    private readonly ILogger<SignalRChatNotifier> _logger;

    public SignalRChatNotifier(IHubContext<ChatHub, IChatClient> hub, ILogger<SignalRChatNotifier> logger)
    {
        _hub = hub;
        _logger = logger;
    }

    public Task MessageCreatedAsync(ChatMessageDto message, bool receiverCanRead, CancellationToken cancellationToken = default) =>
        SafelyAsync("message", async () =>
        {
            var sender = _hub.Clients.User(message.SenderId.ToString());
            var receiver = _hub.Clients.User(message.ReceiverId.ToString());
            await Task.WhenAll(
                sender.MessageCreated(message),
                sender.InboxChanged(),
                receiverCanRead ? receiver.MessageCreated(message) : receiver.ConversationChanged(new ChatConversationChange(message.SenderId)),
                receiver.InboxChanged());
        });

    public Task MessagesReadAsync(int readerId, int senderId, CancellationToken cancellationToken = default) =>
        SafelyAsync("read receipt", () => Task.WhenAll(
            _hub.Clients.User(senderId.ToString()).MessagesRead(new ChatReadReceipt(readerId)),
            // The reader's other tabs clear their unread badges.
            _hub.Clients.User(readerId.ToString()).InboxChanged()));

    public Task ConversationChangedAsync(int userId, int otherUserId, CancellationToken cancellationToken = default) =>
        SafelyAsync("conversation change", () => Task.WhenAll(
            _hub.Clients.User(userId.ToString()).ConversationChanged(new ChatConversationChange(otherUserId)),
            _hub.Clients.User(userId.ToString()).InboxChanged(),
            _hub.Clients.User(otherUserId.ToString()).ConversationChanged(new ChatConversationChange(userId)),
            _hub.Clients.User(otherUserId.ToString()).InboxChanged()));

    private async Task SafelyAsync(string kind, Func<Task> push)
    {
        try
        {
            await push();
        }
        catch (Exception exception)
        {
            // The change is already saved; clients catch up when they reconnect or re-fetch.
            _logger.LogWarning(exception, "Real-time chat {Kind} push failed.", kind);
        }
    }
}
