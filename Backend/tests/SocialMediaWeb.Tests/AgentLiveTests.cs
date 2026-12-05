using System.Net;
using System.Net.Http.Json;
using SocialMediaWeb.Dtos;
using Xunit.Abstractions;

namespace SocialMediaWeb.Tests;

// Explicit opt-in: these tests consume real model calls. Never enabled in normal test runs.
public sealed class LiveGenAiFactAttribute : FactAttribute
{
    public LiveGenAiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUN_LIVE_GENAI") != "1")
            Skip = "Set RUN_LIVE_GENAI=1 and GenAI__ApiKey/Model for live model checks.";
    }
}

public sealed class AgentLiveTests(ITestOutputHelper output)
{
    [LiveGenAiFact]
    public async Task ConfiguredProvider_CompletesTextAndBothWorkflows()
    {
        var apiKey = Environment.GetEnvironmentVariable("GenAI__ApiKey");
        var model = Environment.GetEnvironmentVariable("GenAI__Model");
        Assert.False(string.IsNullOrWhiteSpace(apiKey), "GenAI__ApiKey is required.");
        Assert.False(string.IsNullOrWhiteSpace(model), "GenAI__Model is required.");
        var url = Environment.GetEnvironmentVariable("GenAI__BaseUrl") ?? "https://integrate.api.nvidia.com/v1";
        var timeout = int.TryParse(Environment.GetEnvironmentVariable("GenAI__TimeoutSeconds"), out var seconds) ? seconds : 90;
        await using var host = new AgentApiTests.AgentHost(url, model!, apiKey!, timeout);
        using var client = host.AuthenticatedClient();
        client.Timeout = TimeSpan.FromSeconds(timeout + 15);
        var textResponse = await client.PostAsJsonAsync("/api/GenAi/generate-text", new
        { prompt = "Write a friendly one-sentence invitation to a community garden opening on Sunday. Do not invent details." });
        Assert.Equal(HttpStatusCode.OK, textResponse.StatusCode);
        var text = await textResponse.Content.ReadFromJsonAsync<GenAiGenerateTextResponseDto>();
        Assert.False(string.IsNullOrWhiteSpace(text!.Text));
        output.WriteLine("Live generate-text passed: {0} characters.", text.Text.Length);
        foreach (var workflow in new[] { "create-post", "repurpose-post" })
        {
            var response = await client.PostAsJsonAsync("/api/GenAi/workflows", new
            {
                workflow,
                brief = "Invite neighbours to our community garden opening on Sunday. Keep it under 80 words; do not invent a time, address or price.",
                sourceText = "Our community garden opens on Sunday. Neighbours are welcome to visit.",
                audience = "Local neighbours", tone = "friendly"
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var draft = await response.Content.ReadFromJsonAsync<AgentWorkflowResponseDto>();
            Assert.False(string.IsNullOrWhiteSpace(draft!.Text));
            Assert.InRange(draft.Text.Length, 1, 2200);
            Assert.Equal(new[] { "Planner", "Writer", "Reviewer", "Editor" }, draft.Steps.Select(s => s.Agent));
            Assert.True(draft.RequiresReview);
            output.WriteLine("Live {0} passed with four stages. Draft: {1}", workflow, draft.Text);
        }
    }
}
