using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Agents;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Controllers;

[Authorize]
[Route("api/[controller]")]
[ApiController]
public sealed class GenAiController(IGenAiClientService textService, IAgentWorkflowService workflows,
    AiUsageQuota quota) : ControllerBase
{
    /// <summary>Model calls each request makes before its safety check: one, or one per workflow stage.</summary>
    private const int TextCalls = 1, WorkflowCalls = 4;

    [HttpGet("workflows")]
    public ActionResult<AgentWorkflowStatusDto> GetWorkflows() => Ok(workflows.GetStatus());

    [HttpPost("generate-text")]
    [EnableRateLimiting("ai")]
    public Task<ActionResult<GenAiGenerateTextResponseDto>> GenerateText(
        GenAiGenerateTextRequestDto request, CancellationToken cancellationToken) =>
        Execute(TextCalls, cancellationToken, async () => new GenAiGenerateTextResponseDto
        {
            Text = await textService.GenerateTextAsync(request.Prompt, cancellationToken)
        });

    [HttpPost("workflows")]
    [EnableRateLimiting("ai")]
    public Task<ActionResult<AgentWorkflowResponseDto>> RunWorkflow(
        AgentWorkflowRequestDto request, CancellationToken cancellationToken) =>
        Execute(WorkflowCalls, cancellationToken, () => workflows.RunAsync(request, cancellationToken));

    private async Task<ActionResult<T>> Execute<T>(int calls, CancellationToken cancellationToken, Func<Task<T>> action)
    {
        try
        {
            // Model binding has already rejected invalid requests, so only real attempts are charged.
            await quota.ConsumeAsync(User.RequireUserId(), quota.CostOf(calls), cancellationToken);
            return Ok(await action());
        }
        catch (ValidationException ex) { return BadRequest(new { error = ex.Message }); }
        catch (GenAiQuotaExceededException ex)
        {
            Response.Headers.RetryAfter = ex.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Problem(statusCode: 429, title: ex.Message);
        }
        catch (GenAiContentRejectedException ex) { return Problem(statusCode: 422, title: ex.Message); }
        catch (GenAiUnavailableException)
        {
            return Problem(statusCode: 503, title: "Text generation is unavailable. Please try again later.");
        }
        catch (TimeoutException)
        {
            return Problem(statusCode: 504, title: "Text generation timed out. Please try again.");
        }
    }
}
