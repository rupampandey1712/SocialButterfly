using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;
using System.Security.Claims;

namespace SocialMediaWeb.Controllers;

[Authorize]
[Route("api/[controller]")]
[ApiController]
public sealed class ChatController : ControllerBase
{
    private const int DefaultConversationLimit = 50;
    private const int MaximumConversationLimit = 100;

    private readonly IChatService _chatService;

    public ChatController(IChatService chatService)
    {
        _chatService = chatService;
    }

    [HttpPost]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("writes")]
    public async Task<ActionResult<QueuedChatMessageDto>> Send(
        SendChatMessageDto request,
        CancellationToken cancellationToken)
    {
        var currentUserId = GetCurrentUserId();
        if (currentUserId is null)
        {
            return Unauthorized();
        }

        try
        {
            var result = await _chatService.QueueMessageAsync(currentUserId.Value, request, cancellationToken);
            return Accepted(result);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    [HttpGet("inbox")]
    public async Task<ActionResult<ChatInboxDto>> Inbox(CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        if (userId is null) return Unauthorized();
        return Ok(await _chatService.GetInboxAsync(userId.Value, cancellationToken));
    }

    [HttpGet("with/{otherUserId:int}")]
    public async Task<ActionResult<IReadOnlyList<ChatMessageDto>>> GetConversation(
        int otherUserId,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        var currentUserId = GetCurrentUserId();
        if (currentUserId is null)
        {
            return Unauthorized();
        }

        try
        {
            var safeLimit = Math.Clamp(limit ?? DefaultConversationLimit, 1, MaximumConversationLimit);
            var messages = await _chatService.GetConversationAsync(
                currentUserId.Value,
                otherUserId,
                safeLimit,
                cancellationToken);
            return Ok(messages);
        }
        catch (UnauthorizedAccessException exception)
        {
            // Message request not yet accepted, or a block: the content stays hidden.
            return StatusCode(StatusCodes.Status403Forbidden, new { error = exception.Message });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    [HttpPut("with/{otherUserId:int}/read")]
    public async Task<IActionResult> MarkRead(int otherUserId, CancellationToken cancellationToken)
    {
        var currentUserId = GetCurrentUserId();
        if (currentUserId is null)
        {
            return Unauthorized();
        }

        var updated = await _chatService.MarkConversationReadAsync(
            currentUserId.Value,
            otherUserId,
            cancellationToken);
        return Ok(new { markedRead = updated });
    }

    /// <summary>Whether the conversation is open, a request either way, declined or blocked.</summary>
    [HttpGet("with/{otherUserId:int}/status")]
    public async Task<ActionResult<ChatConversationStateDto>> Status(int otherUserId, CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        if (userId is null) return Unauthorized();
        return Ok(await _chatService.GetConversationStateAsync(userId.Value, otherUserId, cancellationToken));
    }

    [HttpPost("requests/{senderId:int}/accept")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("writes")]
    public Task<IActionResult> Accept(int senderId, CancellationToken cancellationToken) => Respond(senderId, true, cancellationToken);

    [HttpPost("requests/{senderId:int}/decline")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("writes")]
    public Task<IActionResult> Decline(int senderId, CancellationToken cancellationToken) => Respond(senderId, false, cancellationToken);

    private async Task<IActionResult> Respond(int senderId, bool accept, CancellationToken cancellationToken)
    {
        var userId = GetCurrentUserId();
        if (userId is null) return Unauthorized();
        try
        {
            await _chatService.RespondToRequestAsync(userId.Value, senderId, accept, cancellationToken);
            return Ok(new { state = accept ? ChatStates.Open : ChatStates.DeclinedByMe });
        }
        catch (KeyNotFoundException exception) { return NotFound(new { error = exception.Message }); }
        catch (ArgumentException exception) { return BadRequest(new { error = exception.Message }); }
    }

    private int? GetCurrentUserId() => User.GetUserId();
}
