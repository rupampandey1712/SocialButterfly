using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Services.Rag;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;

namespace SocialMediaWeb.Tests;

public sealed class RagIntegrationFactAttribute : FactAttribute
{
    public RagIntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUN_RAG_INTEGRATION") != "1") Skip = "Start Chroma/Redis and set RUN_RAG_INTEGRATION=1.";
    }
}

public sealed class RagIntegrationTests
{
    [RagIntegrationFact]
    public async Task HttpApi_UsesRealAgentSdkAndVectors_CachesAnswers_AndInvalidatesEdits()
    {
        var simulation = Environment.GetEnvironmentVariable("GENAI_SIMULATION_URL");
        Assert.False(string.IsNullOrEmpty(simulation), "Start the Postman simulation and set GENAI_SIMULATION_URL.");
        // A separate embedding identity isolates each test database's corpus revision.
        await using var parent = new AgentApiTests.AgentHost(simulation, "rag-grounded");
        await using var host = parent.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Embeddings:BaseUrl"] = simulation, ["Embeddings:ApiKey"] = "simulation-only",
                ["Embeddings:Model"] = "embedding-simulation-" + Guid.NewGuid().ToString("N"),
                ["Embeddings:Dimensions"] = "4"
            })));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/Rag/status")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AgentApiTests.AgentHost.Token());
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Posts.Add(new SocialMediaPost { Id = 456, UserId = 123, Descriprion = "The garden opens Sunday.", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var status = await client.GetFromJsonAsync<RagStatus>("/api/Rag/status");
        Assert.True(status!.Available); Assert.True(status.CacheAvailable);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/Rag/ask", new { question = "x" })).StatusCode);
        var question = "When does the garden open? " + Guid.NewGuid().ToString("N");
        async Task<RagAnswer> Ask()
        {
            var response = await client.PostAsJsonAsync("/api/Rag/ask", new { question, scope = "following" });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<RagAnswer>())!;
        }
        var first = await Ask();
        Assert.False(first.Cached); Assert.True(first.Found);
        Assert.Contains("Sunday", first.Answer);
        Assert.Equal("/p/456", Assert.Single(first.Sources).Url);
        var cached = await Ask();
        Assert.True(cached.Cached); Assert.Equal(first.Answer, cached.Answer);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Posts.Single().Descriprion = "The garden opens Monday.";
            await db.SaveChangesAsync();
        }
        var edited = await Ask();
        Assert.False(edited.Cached); Assert.Contains("Monday", edited.Answer);
        Assert.True(edited.CorpusVersion > first.CorpusVersion);
    }

    [RagIntegrationFact]
    public async Task RealRedis_ReadsWritesExpiresAndOwnsOnlyItsOwnLock()
    {
        await using var cache = new RedisRagCache(Options.Create(new RedisOptions()), NullLogger<RedisRagCache>.Instance);
        var key = "sb:integration:" + Guid.NewGuid().ToString("N");
        Assert.True(await cache.IsAvailableAsync(default));
        await cache.SetAsync(key, new[] { "value" }, TimeSpan.FromSeconds(1), default);
        Assert.Equal("value", Assert.Single((await cache.GetAsync<string[]>(key, default))!));
        var lease = await cache.AcquireAsync(key + ":lock", TimeSpan.FromSeconds(10), default);
        Assert.True(lease.Acquired);
        Assert.False((await cache.AcquireAsync(key + ":lock", TimeSpan.FromSeconds(10), default)).Acquired);
        await cache.ReleaseAsync(key + ":lock", new CacheLease(true, true, "not-the-owner"));
        Assert.False((await cache.AcquireAsync(key + ":lock", TimeSpan.FromSeconds(10), default)).Acquired);
        await cache.ReleaseAsync(key + ":lock", lease);
        var nextLease = await cache.AcquireAsync(key + ":lock", TimeSpan.FromSeconds(10), default);
        Assert.True(nextLease.Acquired);
        await cache.ReleaseAsync(key + ":lock", nextLease);
        await Task.Delay(1100);
        Assert.Null(await cache.GetAsync<string[]>(key, default));
    }

    [RagIntegrationFact]
    public async Task RealChroma_StoresVectors_FiltersAuthors_AndPrunesOnlyOwnedOldCollections()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var store = new ChromaVectorStore(http, Options.Create(new ChromaOptions()));
        Assert.True(await store.IsAvailableAsync(default));
        var prefix = "sb_integration_" + Guid.NewGuid().ToString("N") + "_v";
        var ids = new List<string>();
        try
        {
            foreach (var version in Enumerable.Range(1, 4)) ids.Add(await store.GetOrCreateAsync(prefix + version, default));
            var id = ids[^1];
            await store.UpsertAsync(id,
                [new("post:1:0", 1, null, 1, "Ava", "Garden opens Sunday"), new("post:2:0", 2, null, 2, "Leo", "A garden event")],
                [[1, 0], [.9f, .1f]], default);
            Assert.Equal(2, await store.CountAsync(id, default));
            var all = await store.SearchAsync(id, [1, 0], 2, null, default);
            Assert.Equal("post:1:0", all[0].Id);
            var filtered = await store.SearchAsync(id, [1, 0], 2, [2], default);
            Assert.Equal("post:2:0", Assert.Single(filtered).Id);
            await store.CleanupAsync(prefix, prefix + "4", default);
            await Assert.ThrowsAsync<RagUnavailableException>(() => store.CountAsync(ids[0], default));
            Assert.Equal(0, await store.CountAsync(ids[1], default));
            Assert.Equal(2, await store.CountAsync(ids[3], default));
        }
        finally
        {
            foreach (var version in Enumerable.Range(1, 4)) using (await http.DeleteAsync("http://localhost:8001/api/v2/tenants/default_tenant/databases/default_database/collections/" + prefix + version)) { }
        }
    }
}
