using System.ComponentModel.DataAnnotations;

namespace SocialMediaWeb.Dtos
{
    public class GenAiGenerateTextRequestDto
    {
        [Required, StringLength(4000)]
        public string Prompt { get; set; } = string.Empty;
    }

    public class GenAiGenerateTextResponseDto
    {
        public string Text { get; set; } = string.Empty;
    }

    public sealed class AgentWorkflowRequestDto : IValidatableObject
    {
        [Required, RegularExpression("^(create-post|repurpose-post)$")]
        public string Workflow { get; set; } = "create-post";
        [Required, StringLength(2000)]
        public string Brief { get; set; } = string.Empty;
        [StringLength(6000)]
        public string? SourceText { get; set; }
        [StringLength(200)]
        public string? Audience { get; set; }
        [Required, RegularExpression("^(friendly|professional|playful)$")]
        public string Tone { get; set; } = "friendly";

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (Workflow == "repurpose-post" && string.IsNullOrWhiteSpace(SourceText))
                yield return new ValidationResult("Source text is required for repurposing.", [nameof(SourceText)]);
        }
    }

    public sealed record AgentWorkflowStepDto(string Agent, string Text);
    public sealed record AgentWorkflowResponseDto(string Workflow, string Text,
        IReadOnlyList<AgentWorkflowStepDto> Steps, bool RequiresReview = true, IReadOnlyList<string>? Warnings = null)
    {
        /// <summary>Soft issues the member should fix while reviewing (for example too many hashtags).</summary>
        public IReadOnlyList<string> Warnings { get; init; } = Warnings ?? [];
    }
    public sealed record AgentWorkflowStatusDto(bool Configured, IReadOnlyList<string> Workflows);
}
