namespace SocialMediaWeb.Dtos;

public sealed class ChatInboxDto
{
    /// <summary>Unread messages in open conversations. Message requests are counted separately.</summary>
    public int UnreadCount { get; set; }
    public List<ChatConversationDto> Conversations { get; set; } = [];
    /// <summary>People who aren't friends asking to message you. Their messages stay hidden until accepted.</summary>
    public List<ChatConversationDto> Requests { get; set; } = [];
    public int RequestCount { get; set; }
}

/// <summary>Conversation permission as seen by one participant.</summary>
public static class ChatStates
{
    public const string Open = "Open";
    public const string RequestSent = "RequestSent";
    public const string RequestReceived = "RequestReceived";
    /// <summary>The other person declined your request.</summary>
    public const string Declined = "Declined";
    /// <summary>You declined their request; hidden from your inbox until you message them.</summary>
    public const string DeclinedByMe = "DeclinedByMe";
    public const string Blocked = "Blocked";
    public const string None = "None";
}

public sealed class ChatConversationStateDto
{
    public string State { get; set; } = ChatStates.None;
    public PostAuthorDto? User { get; set; }
    /// <summary>For a received request: how many messages are waiting.</summary>
    public int PendingCount { get; set; }
}

public sealed class ChatConversationDto
{
    public int UserId { get; set; }
    public string? Name { get; set; }
    public string? ImagePath { get; set; }
    public int UnreadCount { get; set; }
    public string State { get; set; } = ChatStates.Open;
    public ChatMessageDto LastMessage { get; set; } = new();
}
