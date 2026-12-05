using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

public sealed class ChatService : IChatService
{
    public const string QueueName = "chat-messages";
    private const int MaximumMessageLength = 2000;

    private readonly ApplicationDbContext _context;
    private readonly IServiceBusService _serviceBus;
    private readonly IChatMessageStore _messageStore;
    private readonly ILogger<ChatService>? _logger;
    private readonly IBlobStorageService? _blobStorage;
    private readonly IChatNotifier? _notifier;

    public ChatService(
        ApplicationDbContext context,
        IServiceBusService serviceBus,
        IChatMessageStore messageStore,
        ILogger<ChatService>? logger = null,
        IBlobStorageService? blobStorage = null,
        IChatNotifier? notifier = null)
    {
        _context = context;
        _serviceBus = serviceBus;
        _messageStore = messageStore;
        _logger = logger;
        _blobStorage = blobStorage;
        _notifier = notifier;
    }

    public async Task<QueuedChatMessageDto> QueueMessageAsync(
        int senderId,
        SendChatMessageDto request,
        CancellationToken cancellationToken = default)
    {
        if (senderId <= 0 || request.ReceiverId <= 0 || senderId == request.ReceiverId)
        {
            throw new ArgumentException("Sender and receiver must be different valid users.");
        }

        var content = request.Content?.Trim() ?? "";
        if ((string.IsNullOrWhiteSpace(content) && request.AttachmentId == null) || content.Length > MaximumMessageLength)
        {
            throw new ArgumentException($"Add a message or attachment; text must be {MaximumMessageLength} characters or fewer.");
        }

        var activeUserCount = await _context.Users
            .CountAsync(user =>
                (user.Id == senderId || user.Id == request.ReceiverId) && !user.IsDeleted && user.SuspendedAt == null,
                cancellationToken);
        if (activeUserCount != 2)
        {
            throw new ArgumentException("Both chat participants must be active users.");
        }

        var receiverCanRead = await AuthorizeSendAsync(senderId, request.ReceiverId, cancellationToken);

        await AttachmentService.ValidateOwnershipAsync(_context, senderId, request.AttachmentId, cancellationToken);
        var messageId = request.ClientMessageId ?? Guid.NewGuid();
        var queueMessage = new ChatQueueMessage(messageId, senderId, request.ReceiverId, content, DateTime.UtcNow, request.AttachmentId);

        // Immediately persist message to SQL so it is reliably available for both users
        await _messageStore.PersistAsync(queueMessage, cancellationToken);

        // Push only what is committed. Content reaches the receiver only once the conversation is open.
        if (_notifier != null)
        {
            var saved = await _context.ChatMessages.AsNoTracking()
                .Where(message => message.MessageId == messageId).Select(ToDto).FirstOrDefaultAsync(cancellationToken);
            if (saved != null) await _notifier.MessageCreatedAsync(saved, receiverCanRead, CancellationToken.None);
        }

        // Also publish to Service Bus for distributed subscribers/background functions if available
        try
        {
            await _serviceBus.SendMessageAsync(
                QueueName,
                queueMessage,
                messageId.ToString("N")).WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to publish chat message {MessageId} to Service Bus. Message was saved to SQL directly.", messageId);
        }

        return new QueuedChatMessageDto { MessageId = messageId };
    }

    public async Task PersistIncomingMessageAsync(
        ChatQueueMessage message,
        CancellationToken cancellationToken = default)
    {
        await _messageStore.PersistAsync(message, cancellationToken);
    }

    public async Task<ChatInboxDto> GetInboxAsync(int userId, CancellationToken cancellationToken = default)
    {
        var rows = await _context.Users.AsNoTracking()
            .Where(user => user.Id != userId && !user.IsDeleted && user.SuspendedAt == null &&
                !_context.Blocks.Any(b => (b.BlockerId == userId && b.BlockedId == user.Id) || (b.BlockerId == user.Id && b.BlockedId == userId)) &&
                _context.ChatMessages.Any(m =>
                (m.SenderId == userId && m.ReceiverId == user.Id) || (m.ReceiverId == userId && m.SenderId == user.Id)))
            .Select(user => new ChatConversationDto
            {
                UserId = user.Id, Name = user.Name, ImagePath = user.ImagePath,
                UnreadCount = _context.ChatMessages.Count(m => m.ReceiverId == userId && m.SenderId == user.Id && !m.IsRead),
                LastMessage = _context.ChatMessages
                    .Where(m => (m.SenderId == userId && m.ReceiverId == user.Id) || (m.ReceiverId == userId && m.SenderId == user.Id))
                    .OrderByDescending(m => m.SentAt).ThenByDescending(m => m.Id)
                    .Select(m => new ChatMessageDto { Id = m.Id, MessageId = m.MessageId, SenderId = m.SenderId,
                        ReceiverId = m.ReceiverId, Content = m.Content, SentAt = m.SentAt, DeliveredAt = m.DeliveredAt, IsRead = m.IsRead,
                        Attachment = m.Attachment == null ? null : new AttachmentDto { Id = m.Attachment.Id, Type = m.Attachment.Type,
                            Name = m.Attachment.Name, ContentType = m.Attachment.ContentType, Size = m.Attachment.Size } })
                    .First() // The Any predicate guarantees a message.
            }).ToListAsync(cancellationToken);
        foreach (var row in rows) row.ImagePath = _blobStorage?.ToPublicUrl(row.ImagePath) ?? row.ImagePath;

        var states = await ClassifyAsync(userId, rows.Select(row => row.UserId).ToList(), cancellationToken);
        foreach (var row in rows) row.State = states[row.UserId];
        var ordered = rows.OrderByDescending(row => row.LastMessage.SentAt).ThenByDescending(row => row.LastMessage.Id).ToList();
        var conversations = ordered.Where(row => row.State is ChatStates.Open or ChatStates.RequestSent or ChatStates.Declined).ToList();
        var requests = ordered.Where(row => row.State == ChatStates.RequestReceived).ToList();
        foreach (var request in requests)
        {
            // The recipient sees who is asking, never the content, until they accept.
            request.LastMessage = new ChatMessageDto { Id = request.LastMessage.Id, SenderId = request.LastMessage.SenderId,
                ReceiverId = request.LastMessage.ReceiverId, SentAt = request.LastMessage.SentAt };
        }
        return new ChatInboxDto
        {
            UnreadCount = conversations.Where(row => row.State == ChatStates.Open).Sum(row => row.UnreadCount),
            Conversations = conversations,
            Requests = requests,
            RequestCount = requests.Count
        };
    }

    public async Task<ChatConversationStateDto> GetConversationStateAsync(int userId, int otherUserId, CancellationToken cancellationToken = default)
    {
        var other = await _context.Users.AsNoTracking().Where(u => u.Id == otherUserId && u.Id != userId).VisibleTo(_context, userId)
            .Select(u => new PostAuthorDto { Id = u.Id, Name = u.Name, ImagePath = u.ImagePath }).FirstOrDefaultAsync(cancellationToken);
        if (other == null) return new ChatConversationStateDto { State = ChatStates.Blocked };
        other.ImagePath = _blobStorage?.ToPublicUrl(other.ImagePath) ?? other.ImagePath;
        var state = (await ClassifyAsync(userId, [otherUserId], cancellationToken))[otherUserId];
        return new ChatConversationStateDto
        {
            State = state,
            User = other,
            PendingCount = state == ChatStates.RequestReceived
                ? await _context.ChatMessages.CountAsync(m => m.SenderId == otherUserId && m.ReceiverId == userId, cancellationToken)
                : 0
        };
    }

    public async Task RespondToRequestAsync(int userId, int senderId, bool accept, CancellationToken cancellationToken = default)
    {
        if (await Audience.IsBlockedAsync(_context, userId, senderId, cancellationToken))
            throw new ArgumentException("This conversation is unavailable.");
        var request = await _context.MessageRequests.FirstOrDefaultAsync(r => r.SenderId == senderId && r.ReceiverId == userId, cancellationToken);
        if (request == null)
        {
            // Conversations started before message requests existed have messages but no request row.
            if (!await _context.ChatMessages.AnyAsync(m => m.SenderId == senderId && m.ReceiverId == userId, cancellationToken))
                throw new KeyNotFoundException("There is no message request from this person.");
            request = new MessageRequest { SenderId = senderId, ReceiverId = userId };
            _context.MessageRequests.Add(request);
        }
        request.Status = accept ? MessageRequestStatus.Accepted : MessageRequestStatus.Declined;
        request.RespondedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        if (_notifier != null) await _notifier.ConversationChangedAsync(userId, senderId, CancellationToken.None);
    }

    /// <summary>
    /// Friends can always message each other. Anyone else starts a message request; replying to a
    /// request (or messaging someone whose request you declined) accepts it.
    /// Returns whether the receiver may read the message (false while it is a pending request).
    /// </summary>
    private async Task<bool> AuthorizeSendAsync(int senderId, int receiverId, CancellationToken cancellationToken)
    {
        if (await Audience.IsBlockedAsync(_context, senderId, receiverId, cancellationToken))
            throw new ArgumentException("You can't message this account.");
        var state = (await ClassifyAsync(senderId, [receiverId], cancellationToken))[receiverId];
        switch (state)
        {
            case ChatStates.Open:
                return true;
            case ChatStates.RequestSent:
                return false;
            case ChatStates.Declined:
                throw new ArgumentException("This person isn't accepting messages from you.");
            case ChatStates.RequestReceived:
            case ChatStates.DeclinedByMe:
                await RespondToRequestAsync(senderId, receiverId, accept: true, cancellationToken);
                return true;
            default:
                _context.MessageRequests.Add(new MessageRequest { SenderId = senderId, ReceiverId = receiverId });
                try { await _context.SaveChangesAsync(cancellationToken); }
                catch (DbUpdateException) { _context.ChangeTracker.Clear(); } // A concurrent first message created it.
                return false;
        }
    }

    private async Task<Dictionary<int, string>> ClassifyAsync(int userId, List<int> others, CancellationToken cancellationToken)
    {
        var friends = (await _context.Friends.AsNoTracking()
            .Where(f => f.IsAccepted && ((f.SenderId == userId && others.Contains(f.ReceiverId!.Value)) || (f.ReceiverId == userId && others.Contains(f.SenderId!.Value))))
            .Select(f => f.SenderId == userId ? f.ReceiverId!.Value : f.SenderId!.Value).ToListAsync(cancellationToken)).ToHashSet();
        var requests = await _context.MessageRequests.AsNoTracking()
            .Where(r => (r.SenderId == userId && others.Contains(r.ReceiverId)) || (r.ReceiverId == userId && others.Contains(r.SenderId)))
            .ToListAsync(cancellationToken);
        var sentTo = (await _context.ChatMessages.AsNoTracking().Where(m => m.SenderId == userId && others.Contains(m.ReceiverId))
            .Select(m => m.ReceiverId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var receivedFrom = (await _context.ChatMessages.AsNoTracking().Where(m => m.ReceiverId == userId && others.Contains(m.SenderId))
            .Select(m => m.SenderId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        return others.Distinct().ToDictionary(other => other, other => Classify(
            friends.Contains(other),
            requests.FirstOrDefault(r => r.SenderId == userId && r.ReceiverId == other),
            requests.FirstOrDefault(r => r.SenderId == other && r.ReceiverId == userId),
            sentTo.Contains(other),
            receivedFrom.Contains(other)));
    }

    /// <summary>
    /// Conversation state for one participant. Two-way conversations that predate message requests
    /// stay open; one-way ones become requests for the recipient.
    /// </summary>
    internal static string Classify(bool friends, MessageRequest? outgoing, MessageRequest? incoming, bool sent, bool received)
    {
        if (friends || outgoing?.Status == MessageRequestStatus.Accepted || incoming?.Status == MessageRequestStatus.Accepted || (sent && received))
            return ChatStates.Open;
        if (incoming?.Status == MessageRequestStatus.Declined) return ChatStates.DeclinedByMe;
        if (outgoing?.Status == MessageRequestStatus.Declined) return ChatStates.Declined;
        if (incoming?.Status == MessageRequestStatus.Pending || (incoming == null && received)) return ChatStates.RequestReceived;
        if (outgoing?.Status == MessageRequestStatus.Pending || sent) return ChatStates.RequestSent;
        return ChatStates.None;
    }

    private static readonly Expression<Func<ChatMessage, ChatMessageDto>> ToDto = message => new ChatMessageDto
    {
        Id = message.Id,
        MessageId = message.MessageId,
        SenderId = message.SenderId,
        ReceiverId = message.ReceiverId,
        Content = message.Content,
        Attachment = message.Attachment == null ? null : new AttachmentDto { Id = message.Attachment.Id,
            Type = message.Attachment.Type, Name = message.Attachment.Name, ContentType = message.Attachment.ContentType, Size = message.Attachment.Size },
        SentAt = message.SentAt,
        DeliveredAt = message.DeliveredAt,
        IsRead = message.IsRead
    };

    public async Task<IReadOnlyList<ChatMessageDto>> GetConversationAsync(
        int userId,
        int otherUserId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0 || otherUserId <= 0 || userId == otherUserId)
        {
            throw new ArgumentException("Conversation users must be different valid users.");
        }
        if (await Audience.IsBlockedAsync(_context, userId, otherUserId, cancellationToken))
            throw new UnauthorizedAccessException("This conversation is unavailable.");
        var state = (await ClassifyAsync(userId, [otherUserId], cancellationToken))[otherUserId];
        if (state is ChatStates.RequestReceived or ChatStates.DeclinedByMe)
            throw new UnauthorizedAccessException("Accept this message request to read the conversation.");

        var mostRecentMessages = await _context.ChatMessages
            .AsNoTracking()
            .Where(message =>
                (message.SenderId == userId && message.ReceiverId == otherUserId) ||
                (message.SenderId == otherUserId && message.ReceiverId == userId))
            .OrderByDescending(message => message.SentAt)
            .ThenByDescending(message => message.Id)
            .Take(limit)
            .Select(ToDto)
            .ToListAsync(cancellationToken);

        return mostRecentMessages
            .OrderBy(message => message.SentAt)
            .ThenBy(message => message.Id)
            .ToList();
    }

    public async Task<int> MarkConversationReadAsync(
        int userId,
        int otherUserId,
        CancellationToken cancellationToken = default)
    {
        // A request can't be read until it is accepted, so it can't be marked read either.
        var state = (await ClassifyAsync(userId, [otherUserId], cancellationToken))[otherUserId];
        if (state != ChatStates.Open) return 0;
        var unreadMessages = await _context.ChatMessages
            .Where(message =>
                message.SenderId == otherUserId &&
                message.ReceiverId == userId &&
                !message.IsRead)
            .ToListAsync(cancellationToken);

        foreach (var message in unreadMessages)
        {
            message.IsRead = true;
        }

        if (unreadMessages.Count > 0)
        {
            await _context.SaveChangesAsync(cancellationToken);
            if (_notifier != null) await _notifier.MessagesReadAsync(userId, otherUserId, CancellationToken.None);
        }

        return unreadMessages.Count;
    }
}
