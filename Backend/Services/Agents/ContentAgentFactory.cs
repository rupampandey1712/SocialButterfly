using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;
using System.ClientModel;
using System.ClientModel.Primitives;

namespace SocialMediaWeb.Services.Agents;

public interface IContentAgentFactory
{
    AIAgent Create(string name, string instructions);
}

/// <summary>One reusable transport; new agents and sessions for every invocation.</summary>
public sealed class ContentAgentFactory(IOptions<GenAiOptions> options) : IContentAgentFactory
{
    private readonly Lazy<IChatClient> client = new(() =>
    {
        var settings = options.Value;
        if (!settings.IsConfigured) throw new GenAiUnavailableException();
        return GenAiTransport.CreateChatClient(settings, settings.Model);
    });

    public AIAgent Create(string name, string instructions) => new ChatClientAgent(client.Value,
        new ChatClientAgentOptions
        {
            Name = name,
            ChatOptions = new ChatOptions
            {
                Instructions = instructions,
                MaxOutputTokens = options.Value.MaxOutputTokens,
                RawRepresentationFactory = _ => GenAiTransport.ProviderOptions(options.Value,
                    options.Value.MaxOutputTokens, options.Value.DisableThinking)
            }
        });
}

/// <summary>Provider connection and request settings shared by the writing agents and the safety check.</summary>
public static class GenAiTransport
{
    public static IChatClient CreateChatClient(GenAiOptions settings, string model) =>
        new OpenAIClient(new ApiKeyCredential(settings.ApiKey), new OpenAIClientOptions
        {
            Endpoint = new Uri(settings.BaseUrl.TrimEnd('/') + "/"),
            // One overall deadline; do not silently multiply paid model calls.
            RetryPolicy = new ClientRetryPolicy(0),
            Transport = new HttpClientPipelineTransport(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })),
            NetworkTimeout = TimeSpan.FromSeconds(settings.TimeoutSeconds)
        }).GetChatClient(model).AsIChatClient();

    public static ChatCompletionOptions ProviderOptions(GenAiOptions settings, int maxOutputTokens, bool disableThinking)
    {
        var result = new ChatCompletionOptions();
#pragma warning disable SCME0001 // SDK-supported JSON patch for compatible providers.
        if (settings.UseLegacyMaxTokens)
        {
            // NIM documents max_tokens. Keep the SDK's newer field out of the payload.
            result.Patch.Remove("$.max_completion_tokens"u8);
            result.Patch.Set("$.max_tokens"u8, maxOutputTokens);
        }
        if (disableThinking)
        {
            // Reasoning models otherwise spend the output budget on hidden thinking.
            result.Patch.Set("$.chat_template_kwargs.enable_thinking"u8, false);
        }
#pragma warning restore SCME0001
        return result;
    }
}
