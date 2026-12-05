using SocialMediaWeb.Dtos;

namespace SocialMediaWeb.Services.Interfaces;

public interface IAgentWorkflowService
{
    AgentWorkflowStatusDto GetStatus();
    Task<AgentWorkflowResponseDto> RunAsync(AgentWorkflowRequestDto request, CancellationToken cancellationToken);
}
