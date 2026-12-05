using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Services.Agents;
using SocialMediaWeb.Services.Classes;

namespace SocialMediaWeb.Tests;

public class AgentWorkflowTests
{
    [Theory]
    [InlineData("create-post", null)]
    [InlineData("repurpose-post", "The garden opens on Sunday.")]
    public async Task Workflow_PassesBriefAndPriorDeliverablesToEachStage(string workflow, string? source)
    {
        var calls = new List<(string Agent, string Input)>();
        var service = Service((name, input, _) =>
        {
            calls.Add((name, input));
            return Task.FromResult($"{name} deliverable");
        });
        var response = await service.RunAsync(new() { Workflow = workflow, Brief = "Garden opening", SourceText = source }, default);
        Assert.Equal(new[] { "Planner", "Writer", "Reviewer", "Editor" }, calls.Select(c => c.Agent));
        Assert.Equal("Editor deliverable", response.Text);
        Assert.True(response.RequiresReview);
        for (var i = 0; i < calls.Count; i++)
        {
            using var json = JsonDocument.Parse(calls[i].Input);
            Assert.Equal("Garden opening", json.RootElement.GetProperty("Request").GetProperty("Brief").GetString());
            Assert.Equal(source, json.RootElement.GetProperty("Request").GetProperty("SourceText").GetString());
            Assert.Equal(i, json.RootElement.GetProperty("Steps").GetArrayLength());
        }
        Assert.Contains("Reviewer deliverable", calls[^1].Input);
    }

    [Fact]
    public async Task ConcurrentRuns_DoNotShareConversation()
    {
        var service = Service((_, input, _) =>
        {
            Assert.False(input.Contains("alpha") && input.Contains("bravo"));
            return Task.FromResult(input.Contains("alpha") ? "alpha draft" : "bravo draft");
        });
        var results = await Task.WhenAll(service.RunAsync(new() { Brief = "alpha" }, default),
            service.RunAsync(new() { Brief = "bravo" }, default));
        Assert.Equal("alpha draft", results[0].Text);
        Assert.Equal("bravo draft", results[1].Text);
    }

    [Theory]
    [InlineData("", "create-post", "friendly", null)]
    [InlineData("   ", "create-post", "friendly", null)]
    [InlineData("brief", "unknown", "friendly", null)]
    [InlineData("brief", "create-post", "unknown", null)]
    [InlineData("brief", "repurpose-post", "friendly", " ")]
    public async Task InvalidRequests_DoNotInvokeProvider(string brief, string workflow, string tone, string? source)
    {
        var service = Service((_, _, _) => throw new Xunit.Sdk.XunitException("Provider must not be called"));
        await Assert.ThrowsAsync<ValidationException>(() => service.RunAsync(new()
        { Brief = brief, Workflow = workflow, Tone = tone, SourceText = source }, default));
    }

    [Fact]
    public async Task OversizedInputs_AreRejected()
    {
        var service = Service((_, _, _) => throw new Xunit.Sdk.XunitException("Provider must not be called"));
        await Assert.ThrowsAsync<ValidationException>(() => service.RunAsync(new() { Brief = new string('x', 2001) }, default));
        await Assert.ThrowsAsync<ValidationException>(() => service.GenerateTextAsync(new string('x', 4001), default));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyProviderResponse_FailsClosed(string response)
    {
        var service = Service((_, _, _) => Task.FromResult(response));
        await Assert.ThrowsAsync<GenAiUnavailableException>(() => service.RunAsync(new() { Brief = "Garden" }, default));
    }

    [Fact]
    public async Task OversizedFinalCaption_IsNotReturnedAsUsableDraft()
    {
        var service = Service((name, _, _) => Task.FromResult(name == "Editor" ? new string('x', 2201) : "OK"));
        await Assert.ThrowsAsync<GenAiUnavailableException>(() => service.RunAsync(new() { Brief = "Garden" }, default));
    }

    [Fact]
    public async Task Failure_StopsLaterStagesAndHidesProviderDetails()
    {
        var calls = new List<string>();
        var service = Service((name, _, _) =>
        {
            calls.Add(name);
            if (name == "Reviewer") throw new HttpRequestException("private-key secret-prompt");
            return Task.FromResult("OK");
        });
        var error = await Assert.ThrowsAsync<GenAiUnavailableException>(() => service.RunAsync(new() { Brief = "Garden" }, default));
        Assert.Equal(new[] { "Planner", "Writer", "Reviewer" }, calls);
        Assert.DoesNotContain("private-key", error.ToString());
    }

    [Fact]
    public async Task Failure_LogsStageAndTypeWithoutProviderDetails()
    {
        var logger = new CapturingLogger();
        var service = Service((name, _, _) => name == "Reviewer"
            ? throw new HttpRequestException("private-key secret-prompt")
            : Task.FromResult("OK"), logger);
        await Assert.ThrowsAsync<GenAiUnavailableException>(() => service.RunAsync(new() { Brief = "Garden" }, default));
        var entry = Assert.Single(logger.Messages);
        Assert.Contains("at Reviewer", entry);
        Assert.Contains(nameof(HttpRequestException), entry);
        Assert.DoesNotContain("private-key", entry);
        Assert.DoesNotContain("TargetInvocationException", entry);
    }

    [Fact]
    public async Task RejectedOutput_LogsStageAndReason()
    {
        var logger = new CapturingLogger();
        var service = Service((name, _, _) => Task.FromResult(name == "Writer" ? " " : "OK"), logger);
        await Assert.ThrowsAsync<GenAiUnavailableException>(() => service.RunAsync(new() { Brief = "Garden" }, default));
        var entry = Assert.Single(logger.Messages);
        Assert.Contains("at Writer", entry);
        Assert.Contains("empty response", entry);
    }

    [Fact]
    public async Task Cancellation_StopsActiveStageAndDoesNotBecomeProviderError()
    {
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var service = Service(async (_, _, token) =>
        {
            calls++;
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return "unreachable";
        });
        var run = service.RunAsync(new() { Brief = "Garden" }, cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task MissingConfiguration_DisablesOnlyGeneration()
    {
        var service = new GenAiClientService(new ScriptedFactory((_, _, _) => throw new Exception()),
            Options.Create(new GenAiOptions()), NullLogger<GenAiClientService>.Instance);
        Assert.False(service.GetStatus().Configured);
        await Assert.ThrowsAsync<GenAiUnavailableException>(() => service.GenerateTextAsync("Hello", default));
    }

    [Theory]
    [InlineData("http://external.example/v1", false)]
    [InlineData("http://127.0.0.1:4010/nim/v1", true)]
    [InlineData("https://integrate.api.nvidia.com/v1", true)]
    [InlineData("https://user:secret@example.com/v1", false)]
    [InlineData("file:///tmp/model", false)]
    public void Configuration_ValidatesProviderAddress(string url, bool valid)
    {
        Assert.Equal(valid, new GenAiOptions { BaseUrl = url, ApiKey = "test", Model = "test" }.IsConfigured);
    }

    private static GenAiClientService Service(Func<string, string, CancellationToken, Task<string>> callback,
        ILogger<GenAiClientService>? logger = null) =>
        new(new ScriptedFactory(callback), Options.Create(new GenAiOptions { ApiKey = "test", Model = "test" }),
            logger ?? NullLogger<GenAiClientService>.Instance);

    private sealed class CapturingLogger : ILogger<GenAiClientService>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    internal sealed class ScriptedFactory(Func<string, string, CancellationToken, Task<string>> callback) : IContentAgentFactory
    {
        public AIAgent Create(string name, string instructions) => new ChatClientAgent(new ScriptedClient(name, callback), instructions, name);
    }

    private sealed class ScriptedClient(string name, Func<string, string, CancellationToken, Task<string>> callback) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => new(new ChatMessage(ChatRole.Assistant,
                await callback(name, messages.Last(m => m.Role == ChatRole.User).Text, cancellationToken)));
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
