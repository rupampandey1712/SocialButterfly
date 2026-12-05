using SocialMediaWeb.Dtos;

namespace SocialMediaWeb.Services.Interfaces;

public interface IChatService
{
    Task<ChatInboxDto> GetInboxAsync(int userId, CancellationToken cancellationToken = default);
    Task<QueuedChatMessageDto> QueueMessageAsync(int senderId, SendChatMessageDto request, CancellationToken cancellationToken = default);
    Task PersistIncomingMessageAsync(ChatQueueMessage message, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ChatMessageDto>> GetConversationAsync(int userId, int otherUserId, int limit, CancellationToken cancellationToken = default);
    Task<int> MarkConversationReadAsync(int userId, int otherUserId, CancellationToken cancellationToken = default);
    Task<ChatConversationStateDto> GetConversationStateAsync(int userId, int otherUserId, CancellationToken cancellationToken = default);
    Task RespondToRequestAsync(int userId, int senderId, bool accept, CancellationToken cancellationToken = default);
}
