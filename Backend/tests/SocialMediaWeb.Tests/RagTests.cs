using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Agents;
using SocialMediaWeb.Services.Rag;

namespace SocialMediaWeb.Tests;

public sealed class RagTests
{
    [Fact]
    public async Task RepeatedAnswersUseCache_AndNeverShareAnswersAcrossUsers()
    {
        await using var test = new Harness();
        var first = await test.Ask(1);
        var repeat = await test.Ask(1);
        Assert.True(first.Found);
        Assert.False(first.Cached);
        Assert.True(repeat.Cached);
        Assert.Equal(first.GeneratedAt, repeat.GeneratedAt);
        Assert.Equal(1, test.Generator.Calls);
        Assert.Equal(1, test.Store.Searches);
        await test.Ask(2);
        Assert.Equal(2, test.Generator.Calls);
        Assert.All(test.Cache.Values.Keys, key => Assert.DoesNotContain("garden", key, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DeletedPostInvalidatesAnExistingAnswer_AndDoesNotGenerateAnUnsupportedAnswer()
    {
        await using var test = new Harness();
        var first = await test.Ask(1);
        test.Db.Posts.Remove(test.Db.Posts.Single());
        await test.Db.SaveChangesAsync();
        var next = await test.Ask(1);
        Assert.True(next.CorpusVersion > first.CorpusVersion);
        Assert.False(next.Found);
        Assert.Empty(next.Sources);
        Assert.False(next.Cached);
        Assert.Equal(1, test.Generator.Calls);
    }

    [Fact]
    public async Task FollowingCacheChangesWhenTheUserFollowsOrUnfollowsSomeone()
    {
        await using var test = new Harness();
        var before = await test.Ask(1, "following");
        Assert.False(before.Found);
        var version = before.CorpusVersion;
        test.Db.Follows.Add(new Follow { FollowerId = 1, FollowingId = 2 });
        await test.Db.SaveChangesAsync();
        var after = await test.Ask(1, "following");
        Assert.Equal(version, after.CorpusVersion);
        Assert.True(after.Found);
        Assert.Equal(2, Assert.Single(test.Store.LastAuthors!, id => id == 2));
        test.Db.Follows.Remove(test.Db.Follows.Single());
        await test.Db.SaveChangesAsync();
        Assert.False((await test.Ask(1, "following")).Found);
    }

    [Fact]
    public async Task CacheHitsStillRespectCurrentSourceAccess()
    {
        await using var test = new Harness();
        Assert.True((await test.Ask(1)).Found);
        test.Corpus.BlockSources = true;
        var result = await test.Ask(1);
        Assert.False(result.Found);
        Assert.Empty(result.Sources);
        Assert.Equal(1, test.Generator.Calls);
    }

    [Fact]
    public async Task AChangeDuringGenerationRejectsTheAnswerInsteadOfCachingIt()
    {
        await using var test = new Harness();
        test.Generator.BeforeReturn = async () => { test.Db.Posts.Single().Descriprion = "Edited content"; await test.Db.SaveChangesAsync(); };
        await Assert.ThrowsAsync<RagChangedException>(() => test.Ask(1));
        Assert.DoesNotContain(test.Cache.Values.Keys, key => key.StartsWith("sb:rag:answer:"));
    }

    [Fact]
    public async Task InvalidCitationsAndFailedGenerationAreNotCached()
    {
        await using var test = new Harness();
        test.Generator.Result = new RagDraft("Unsupported", ["post:999:0"]);
        await Assert.ThrowsAsync<RagUnavailableException>(() => test.Ask(1));
        Assert.DoesNotContain(test.Cache.Values.Keys, key => key.StartsWith("sb:rag:answer:"));
    }

    [Fact]
    public async Task RedisOutageBypassesCaching_AndConcurrentAnswerLocksAvoidDuplicateModelCalls()
    {
        await using var test = new Harness();
        test.Cache.Available = false;
        Assert.False((await test.Ask(1)).Cached);
        Assert.False((await test.Ask(1)).Cached);
        Assert.Equal(2, test.Generator.Calls);
        test.Cache.Available = true;
        test.Cache.Busy = true;
        await Assert.ThrowsAsync<RagBusyException>(() => test.Ask(1));
        Assert.Equal(2, test.Generator.Calls);
    }

    [Fact]
    public async Task CorpusExcludesDeletedAndPendingAuthors_AndAllPrivateMessages()
    {
        await using var test = new Harness();
        test.Db.Users.AddRange(new User { Id = 3, Name = "Deleted", IsDeleted = true }, new User { Id = 4, Name = "Pending", EmailConfirmationRequired = true });
        test.Db.Posts.AddRange(new SocialMediaPost { Id = 20, UserId = 3, Descriprion = "deleted marker" }, new SocialMediaPost { Id = 21, UserId = 4, Descriprion = "pending marker" });
        test.Db.Comments.Add(new Comment { Id = 30, UserId = 3, PostId = 10, Text = "deleted comment marker" });
        test.Db.ChatMessages.Add(new ChatMessage { MessageId = Guid.NewGuid(), SenderId = 1, ReceiverId = 2, Content = "PRIVATE_MESSAGE_MARKER" });
        await test.Db.SaveChangesAsync();
        var docs = await test.Corpus.ReadAsync(default);
        Assert.Single(docs);
        Assert.DoesNotContain(docs, document => document.Text.Contains("marker", StringComparison.OrdinalIgnoreCase));
        var version = await test.Corpus.VersionAsync(default);
        test.Db.Posts.Single(post => post.Id == 10).Descriprion = "Updated garden opening";
        await test.Db.SaveChangesAsync();
        Assert.True(await test.Corpus.VersionAsync(default) > version);
    }

    [Fact]
    public async Task EmbeddingsUseTheProviderContract_ReorderByIndex_AndReuseRedisValues()
    {
        var cache = new TestCache();
        var calls = 0;
        using var http = new HttpClient(new Handler(async request =>
        {
            calls++;
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("passage", body.RootElement.GetProperty("input_type").GetString());
            Assert.Equal("float", body.RootElement.GetProperty("encoding_format").GetString());
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"data\":[{\"index\":1,\"embedding\":[0,1]},{\"index\":0,\"embedding\":[1,0]}]}", Encoding.UTF8, "application/json") };
        }));
        var client = new NimTextEmbeddings(http, Options.Create(new EmbeddingOptions { ApiKey = "test-only", Dimensions = 2 }), cache);
        var vectors = await client.EmbedAsync(["first", "second"], "passage", null, default);
        Assert.Equal(new float[] { 1, 0 }, vectors[0]);
        Assert.Equal(new float[] { 0, 1 }, vectors[1]);
        await client.EmbedAsync(["first", "second"], "passage", null, default);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(503, "provider-secret")]
    [InlineData(200, "invalid json")]
    [InlineData(200, "{\"data\":[{\"index\":0,\"embedding\":[0,0]}]}")]
    public async Task EmbeddingFailuresAreSafeAndNeverCached(int status, string body)
    {
        var cache = new TestCache();
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) })));
        var client = new NimTextEmbeddings(http, Options.Create(new EmbeddingOptions { ApiKey = "private-key", Dimensions = 2 }), cache);
        var error = await Assert.ThrowsAsync<RagUnavailableException>(() => client.EmbedAsync(["text"], "query", 1, default));
        Assert.DoesNotContain("provider-secret", error.Message);
        Assert.DoesNotContain("private-key", error.Message);
        Assert.Empty(cache.Values);
    }

    [Theory]
    [InlineData("{\"answer\":\"Garden opens Sunday\",\"citations\":[\"post:10:0\"],\"found\":true}", true)]
    [InlineData("{\"answer\":\"Unsupported\",\"citations\":[\"post:99:0\"],\"found\":true}", false)]
    [InlineData("{\"answer\":\"Unsupported\",\"citations\":[],\"found\":true}", false)]
    [InlineData("not json", false)]
    public async Task AgentGenerationRequiresWellFormedGroundedCitations(string output, bool valid)
    {
        var generator = new RagAnswerGenerator(new AgentWorkflowTests.ScriptedFactory((_, _, _) => Task.FromResult(output)), Options.Create(AgentConfig()));
        var action = () => generator.GenerateAsync("When is the opening?", [new RagDocument("post:10:0", 10, null, 2, "Ava", "Garden opens Sunday")], default);
        if (valid) Assert.Equal("post:10:0", Assert.Single((await action()).Citations));
        else await Assert.ThrowsAsync<RagUnavailableException>(action);
    }

    internal static GenAiOptions AgentConfig() => new() { ApiKey = "test-only", Model = "test-model", TimeoutSeconds = 10 };
    private sealed class Harness : IAsyncDisposable
    {
        public ApplicationDbContext Db { get; } = TestDbContextFactory.Create();
        public TestCache Cache { get; } = new();
        public TestStore Store { get; } = new();
        public TestGenerator Generator { get; } = new();
        public FilteringCorpus Corpus { get; }
        private readonly RagIndexCoordinator coordinator = new();
        private readonly RagService service;
        public Harness()
        {
            Db.Users.AddRange(new User { Id = 1, Name = "Leo" }, new User { Id = 2, Name = "Ava" });
            Db.Posts.Add(new SocialMediaPost { Id = 10, UserId = 2, Descriprion = "The community garden opens Sunday.", CreatedAt = DateTime.UtcNow });
            Db.SaveChanges();
            var settings = Options.Create(new RagOptions());
            Corpus = new FilteringCorpus(new RagCorpus(Db, settings));
            service = new RagService(Corpus, new TestEmbeddings(), Store, Cache, Generator, coordinator, settings,
                Options.Create(new EmbeddingOptions { ApiKey = "test-only", Dimensions = 2 }), Options.Create(AgentConfig()), NullLogger<RagService>.Instance);
        }
        public Task<RagAnswer> Ask(int user, string scope = "all") => service.AskAsync(user, new() { Question = "When does the garden open?", Scope = scope }, default);
        public async ValueTask DisposeAsync() { coordinator.Dispose(); await Db.DisposeAsync(); }
    }
    internal sealed class TestCache : IRagCache
    {
        public Dictionary<string, string> Values { get; } = new();
        public bool Available { get; set; } = true;
        public bool Busy { get; set; }
        public Task<T?> GetAsync<T>(string key, CancellationToken token) where T : class => Task.FromResult(Available && Values.TryGetValue(key, out var value) ? JsonSerializer.Deserialize<T>(value) : null);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken token) where T : class { if (Available) Values[key] = JsonSerializer.Serialize(value); return Task.CompletedTask; }
        public Task<CacheLease> AcquireAsync(string key, TimeSpan ttl, CancellationToken token) => Task.FromResult(new CacheLease(Available && !Busy, Available, "test"));
        public Task ReleaseAsync(string key, CacheLease lease) => Task.CompletedTask;
        public Task<bool> IsAvailableAsync(CancellationToken token) => Task.FromResult(Available);
    }
    private sealed class TestEmbeddings : ITextEmbeddings
    {
        public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, string inputType, int? userId, CancellationToken token) => Task.FromResult(texts.Select(_ => new float[] { 1, 0 }).ToArray());
    }
    private sealed class TestStore : IRagVectorStore
    {
        private readonly Dictionary<string, Dictionary<string, RagDocument>> collections = new();
        public int Searches { get; private set; }
        public int[]? LastAuthors { get; private set; }
        public Task<string> GetOrCreateAsync(string name, CancellationToken token) { collections.TryAdd(name, new()); return Task.FromResult(name); }
        public Task<int> CountAsync(string collection, CancellationToken token) => Task.FromResult(collections[collection].Count);
        public Task UpsertAsync(string collection, IReadOnlyList<RagDocument> documents, float[][] embeddings, CancellationToken token) { foreach (var document in documents) collections[collection][document.Id] = document; return Task.CompletedTask; }
        public Task<IReadOnlyList<RagMatch>> SearchAsync(string collection, float[] embedding, int take, int[]? authorIds, CancellationToken token)
        {
            Searches++; LastAuthors = authorIds;
            return Task.FromResult<IReadOnlyList<RagMatch>>(collections[collection].Values.Where(document => authorIds == null || authorIds.Contains(document.PostAuthorId)).Take(take).Select(document => new RagMatch(document.Id, .1)).ToArray());
        }
        public Task CleanupAsync(string prefix, string keep, CancellationToken token) => Task.CompletedTask;
        public Task<bool> IsAvailableAsync(CancellationToken token) => Task.FromResult(true);
    }
    private sealed class TestGenerator : IRagAnswerGenerator
    {
        public int Calls { get; private set; }
        public RagDraft? Result { get; set; }
        public Func<Task>? BeforeReturn { get; set; }
        public async Task<RagDraft> GenerateAsync(string question, IReadOnlyList<RagDocument> documents, CancellationToken token)
        {
            Calls++;
            if (BeforeReturn != null) await BeforeReturn();
            return Result ?? new RagDraft(documents[0].Text, [documents[0].Id]);
        }
    }
    private sealed class FilteringCorpus(IRagCorpus inner) : IRagCorpus
    {
        public bool BlockSources { get; set; }
        public Task<long> VersionAsync(CancellationToken token) => inner.VersionAsync(token);
        public Task<IReadOnlyList<RagDocument>> ReadAsync(CancellationToken token) => inner.ReadAsync(token);
        public Task<int[]?> AuthorsAsync(int viewerId, string scope, CancellationToken token) => inner.AuthorsAsync(viewerId, scope, token);
        public Task<IReadOnlyList<RagDocument>> ResolveAsync(IReadOnlyList<string> ids, int[]? authors, CancellationToken token) => BlockSources ? Task.FromResult<IReadOnlyList<RagDocument>>([]) : inner.ResolveAsync(ids, authors, token);
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
