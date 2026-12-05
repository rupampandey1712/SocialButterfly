using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;

namespace SocialMediaWeb.Tests;

public sealed class RagLiveFactAttribute : FactAttribute
{
    public RagLiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUN_RAG_LIVE") != "1") Skip = "Set RUN_RAG_LIVE=1 and live provider configuration to test synthetic content only.";
    }
}

public sealed class RagLiveTests
{
    [RagLiveFact]
    public async Task LiveProvider_AnswersOnlySyntheticFixture_AndCachesTheResult()
    {
        var baseUrl = Environment.GetEnvironmentVariable("GENAI_BASE_URL")!;
        var key = Environment.GetEnvironmentVariable("GENAI_API_KEY")!;
        var model = Environment.GetEnvironmentVariable("GENAI_MODEL")!;
        Assert.False(string.IsNullOrWhiteSpace(key));
        await using var parent = new AgentApiTests.AgentHost(baseUrl, model, key, 90);
        await using var host = parent.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Embeddings:BaseUrl"] = baseUrl, ["Embeddings:ApiKey"] = key,
                ["Embeddings:Model"] = "nvidia/nemotron-3.5-embed-1b", ["Embeddings:Dimensions"] = "2048",
                ["GenAI:DisableThinking"] = "true", ["GenAI:UseLegacyMaxTokens"] = "true",
                // A separate corpus identity from the real application's default limits.
                ["Rag:MaxIndexedPosts"] = "1", ["Rag:MaxIndexedComments"] = "1"
            })));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.Timeout = TimeSpan.FromSeconds(240);
        client.DefaultRequestHeaders.Authorization = new("Bearer", AgentApiTests.AgentHost.Token());
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Posts.Add(new SocialMediaPost { Id = 456, UserId = 123, Descriprion = "Synthetic test fixture: The demonstration garden opens Sunday at 9 AM. Entry is free.", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var question = "When does the demonstration garden open and how much is entry? " + Guid.NewGuid().ToString("N");
        async Task<RagAnswer> Ask()
        {
            using var response = await client.PostAsJsonAsync("/api/Rag/ask", new { question });
            Assert.True(response.IsSuccessStatusCode, $"RAG returned HTTP {(int)response.StatusCode}.");
            return (await response.Content.ReadFromJsonAsync<RagAnswer>())!;
        }
        var first = await Ask();
        Assert.True(first.Found); Assert.False(first.Cached);
        Assert.Contains("Sunday", first.Answer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("free", first.Answer, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("/p/456", Assert.Single(first.Sources).Url);
        var second = await Ask();
        Assert.True(second.Cached); Assert.Equal(first.Answer, second.Answer);
    }
}
