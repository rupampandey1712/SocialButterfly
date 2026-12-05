using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Agents;
using SocialMediaWeb.Services.Rag;
using SocialMediaWeb.Services.Classes;

namespace SocialMediaWeb.Controllers;

[Authorize]
[ApiController]
[Route("api/Rag")]
public sealed class RagController(RagService service) : ControllerBase
{
    [HttpGet("status")]
    public async Task<ActionResult<RagStatus>> Status(CancellationToken token)
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await service.StatusAsync(token));
    }
    [HttpPost("ask")]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<RagAnswer>> Ask(RagAskRequest request, CancellationToken token)
    {
        Response.Headers.CacheControl = "private, no-store";
        try { return Ok(await service.AskAsync(User.RequireUserId(), request, token)); }
        catch (ArgumentException error) { return BadRequest(new { message = error.Message }); }
        catch (RagChangedException error) { return Conflict(new { message = error.Message }); }
        catch (GenAiQuotaExceededException error)
        {
            Response.Headers.RetryAfter = error.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(429, new { message = error.Message });
        }
        catch (RagBusyException error) { Response.Headers.RetryAfter = "2"; return StatusCode(429, new { message = error.Message }); }
        catch (RagUnavailableException error) { return Problem(statusCode: 503, title: error.Message); }
        catch (TimeoutException) { return Problem(statusCode: 504, title: "The search took too long. Please try again."); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Problem(statusCode: 504, title: "The search took too long. Please try again."); }
    }
}
