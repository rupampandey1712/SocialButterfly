using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Services.Agents;

namespace SocialMediaWeb.Tests;

/// <summary>Checks the JSON the real OpenAI SDK sends to the provider, using a loopback stand-in.</summary>
public sealed class AgentProviderPayloadTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisableThinking_ControlsChatTemplateKwargs(bool disableThinking)
    {
        var body = await CaptureRequestAsync(new GenAiOptions { DisableThinking = disableThinking });

        Assert.Equal(1000, body.GetProperty("max_tokens").GetInt32());
        if (disableThinking)
            Assert.False(body.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
        else
            Assert.False(body.TryGetProperty("chat_template_kwargs", out _));
    }

    private static async Task<JsonElement> CaptureRequestAsync(GenAiOptions settings)
    {
        JsonElement? captured = null;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapPost("/v1/chat/completions", async (HttpRequest request) =>
        {
            captured = (await JsonDocument.ParseAsync(request.Body)).RootElement.Clone();
            return Results.Json(new
            {
                id = "chatcmpl-test", @object = "chat.completion", created = 1, model = "test-model",
                choices = new[] { new { index = 0, finish_reason = "stop",
                    message = new { role = "assistant", content = "Draft" } } },
                usage = new { prompt_tokens = 1, completion_tokens = 1, total_tokens = 2 }
            });
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        settings.BaseUrl = address + "/v1";
        settings.ApiKey = "test-key";
        settings.Model = "test-model";
        var agent = new ContentAgentFactory(Options.Create(settings)).Create("Writer", "Write.");
        var response = await agent.RunAsync("Garden opening");

        Assert.Equal("Draft", response.Text);
        return captured ?? throw new Xunit.Sdk.XunitException("Provider was not called.");
    }
}
