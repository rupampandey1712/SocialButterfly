using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;

namespace SocialMediaWeb.Hubs;

/// <summary>
/// Real-time delivery channel for chat. It is push-only: clients never send messages through the
/// hub. Writes still go through <c>POST /api/Chat</c> (validation, rate limits, CSRF, SQL and
/// Service Bus); the server pushes the saved result to each participant's connections here.
/// </summary>
[Authorize]
public sealed class ChatHub : Hub<IChatClient>
{
    public const string Path = "/api/hubs/chat";

    private readonly HashSet<string> _allowedOrigins;

    public ChatHub(IConfiguration configuration)
    {
        _allowedOrigins = AllowedOrigins.From(configuration);
    }

    public override Task OnConnectedAsync()
    {
        // The WebSocket upgrade is a GET, so the CSRF middleware's origin check does not run on it.
        // Refuse connections opened by other sites (cross-site WebSocket hijacking).
        var request = Context.GetHttpContext()?.Request;
        var origin = request?.Headers.Origin.ToString();
        if (request != null && !string.IsNullOrEmpty(origin) &&
            !string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase) &&
            !_allowedOrigins.Contains(origin))
        {
            Context.Abort();
            return Task.CompletedTask;
        }

        if (Context.User?.GetUserId() is null)
        {
            Context.Abort();
        }
        return base.OnConnectedAsync();
    }
}

/// <summary>Events the server pushes to browsers. Method names are the client event names.</summary>
public interface IChatClient
{
    /// <summary>A message the recipient may read (or the sender's own message, for their other tabs).</summary>
    Task MessageCreated(Dtos.ChatMessageDto message);

    /// <summary>The other participant read this user's messages.</summary>
    Task MessagesRead(ChatReadReceipt receipt);

    /// <summary>Request state with this user changed (accepted, declined, or a new request arrived).</summary>
    Task ConversationChanged(ChatConversationChange change);

    /// <summary>The inbox list or unread counts changed; re-fetch <c>GET /api/Chat/inbox</c>.</summary>
    Task InboxChanged();
}

public sealed record ChatReadReceipt(int ReaderId);

public sealed record ChatConversationChange(int UserId);

/// <summary>Routes <c>Clients.User(id)</c> by the same claim the API uses for the current user.</summary>
public sealed class ChatUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User?.GetUserId()?.ToString();
}
