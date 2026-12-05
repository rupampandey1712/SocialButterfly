using SocialMediaWeb.Dtos;

namespace SocialMediaWeb.Services.Interfaces;

/// <summary>
/// Pushes chat changes to connected clients. Call it only after the change is committed to SQL,
/// so nobody is shown something that later fails to save. Delivery is best effort: clients
/// re-fetch on (re)connect, so implementations must never throw into the caller's request.
/// </summary>
public interface IChatNotifier
{
    /// <param name="receiverCanRead">False while the message is an unaccepted request: the
    /// recipient then only learns the inbox changed, never the content.</param>
    Task MessageCreatedAsync(ChatMessageDto message, bool receiverCanRead, CancellationToken cancellationToken = default);

    Task MessagesReadAsync(int readerId, int senderId, CancellationToken cancellationToken = default);

    Task ConversationChangedAsync(int userId, int otherUserId, CancellationToken cancellationToken = default);
}
