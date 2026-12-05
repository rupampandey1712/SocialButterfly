using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Services.Agents;

namespace SocialMediaWeb.Services.Rag;

public sealed class RagService(IRagCorpus corpus, ITextEmbeddings embeddings, IRagVectorStore vectors, IRagCache cache,
    IRagAnswerGenerator generator, RagIndexCoordinator coordinator, IOptions<RagOptions> options,
    IOptions<EmbeddingOptions> embeddingOptions, IOptions<GenAiOptions> agentOptions, ILogger<RagService> logger,
    AiUsageQuota? quota = null)
{
    private const string NotFound = "I couldn't find enough information in recent posts to answer that. Try a more specific question.";
    private string CollectionPrefix => "sb_" + RagHash.Of($"{embeddingOptions.Value.Identity}|{options.Value.MaxIndexedPosts}|{options.Value.MaxIndexedComments}")[..16] + "_v";
    public async Task<RagStatus> StatusAsync(CancellationToken token)
    {
        var chroma = vectors.IsAvailableAsync(token);
        var redis = cache.IsAvailableAsync(token);
        await Task.WhenAll(chroma, redis);
        var configured = embeddingOptions.Value.IsConfigured && agentOptions.Value.IsConfigured;
        return new RagStatus(configured, configured && chroma.Result, redis.Result);
    }

    public async Task<RagAnswer> AskAsync(int viewerId, RagAskRequest request, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Trim().Length is < 3 or > 1000 || request.Scope is not ("all" or "following"))
            throw new ArgumentException("Enter a question between 3 and 1000 characters and choose a valid scope.");
        if (!embeddingOptions.Value.IsConfigured || !agentOptions.Value.IsConfigured) throw new RagUnavailableException("The answer assistant");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(210));
        var cancellation = deadline.Token;
        var question = Regex.Replace(request.Question.Trim(), @"\s+", " ");
        var version = await corpus.VersionAsync(cancellation);
        var authors = await corpus.AuthorsAsync(viewerId, request.Scope, cancellation);
        var audience = authors == null ? "all" : string.Join(',', authors);
        var settings = options.Value;
        var identity = RagHash.Of($"prompt-v1|{embeddingOptions.Value.Identity}|{agentOptions.Value.BaseUrl}|{agentOptions.Value.Model}|{agentOptions.Value.DisableThinking}|{agentOptions.Value.MaxOutputTokens}|{settings.TopK}|{settings.MaxDistance}|{settings.MaxIndexedPosts}|{settings.MaxIndexedComments}|{audience}|{question}");
        var key = $"sb:rag:answer:{viewerId}:{version}:{identity}";
        var cached = await ReadAnswerAsync(key, version, authors, cancellation);
        if (cached != null) return cached;
        var retrievalKey = $"sb:rag:retrieve:{viewerId}:{version}:{identity}";
        var matches = await cache.GetAsync<List<RagMatch>>(retrievalKey, cancellation);
        if (matches?.Any(match => match == null || string.IsNullOrWhiteSpace(match.Id) || !double.IsFinite(match.Distance)) == true) matches = null;
        var retrievalCached = matches != null;
        if (matches == null)
        {
            var query = (await embeddings.EmbedAsync([question], "query", viewerId, cancellation))[0];
            var collectionName = CollectionPrefix + version;
            for (var attempt = 0; ; attempt++)
            {
                var collection = await EnsureIndexAsync(collectionName, version, cancellation);
                if (collection.Count == 0) { matches = []; break; }
                try
                {
                    matches = (await vectors.SearchAsync(collection.Id, query, Math.Min(Math.Clamp(settings.TopK, 1, 12), collection.Count), authors, cancellation))
                        .Where(match => match.Distance <= Math.Clamp(settings.MaxDistance, 0, 2)).ToList();
                    break;
                }
                catch (RagUnavailableException) when (attempt == 0) { coordinator.Forget(collectionName); }
            }
            await CheckVersionAsync(version, cancellation);
            await cache.SetAsync(retrievalKey, matches, TimeSpan.FromSeconds(Math.Clamp(settings.RetrievalCacheSeconds, 1, 1800)), cancellation);
        }
        // Always resolve IDs against current SQL data. Redis and Chroma are never access authorities.
        var documents = await corpus.ResolveAsync(matches.Select(match => match.Id).ToArray(), authors, cancellation);
        var byId = documents.ToDictionary(document => document.Id);
        var ordered = matches.Where(match => byId.ContainsKey(match.Id)).Select(match => byId[match.Id]).DistinctBy(document => document.Id).ToArray();
        await CheckVersionAsync(version, cancellation);
        if (ordered.Length == 0)
        {
            var empty = new RagAnswer(NotFound, [], false, DateTime.UtcNow, version, RetrievalCached: retrievalCached);
            await cache.SetAsync(key, empty, TimeSpan.FromSeconds(30), cancellation);
            return empty;
        }
        var lockKey = key + ":lock";
        var lease = await cache.AcquireAsync(lockKey, TimeSpan.FromSeconds(210), cancellation);
        if (lease.Available && !lease.Acquired) throw new RagBusyException();
        try
        {
            cached = await ReadAnswerAsync(key, version, authors, cancellation);
            if (cached != null) return cached;
            // Only a fresh answer costs a model call; cached answers above are free.
            if (quota != null) await quota.ConsumeAsync(viewerId, 1, cancellation);
            var draft = await generator.GenerateAsync(question, ordered, cancellation);
            var ids = draft.Citations.Distinct().ToArray();
            if (draft.Found && (ids.Length == 0 || ids.Any(id => !byId.ContainsKey(id)))) throw new RagUnavailableException("The answer assistant");
            await CheckVersionAsync(version, cancellation);
            var fresh = await corpus.ResolveAsync(ids, authors, cancellation);
            if (draft.Found && fresh.Count != ids.Length) throw new RagChangedException();
            var sources = draft.Found ? ids.Select(id => byId[id]).DistinctBy(document => document.PostId)
                .Select(document => new RagSource(document.Id, document.PostId, document.CommentId, document.Author,
                    document.Text[..Math.Min(240, document.Text.Length)], $"/p/{document.PostId}")).ToArray() : [];
            await CheckVersionAsync(version, cancellation);
            var answer = new RagAnswer(draft.Found ? draft.Answer : NotFound, sources, draft.Found, DateTime.UtcNow, version, RetrievalCached: retrievalCached);
            await cache.SetAsync(key, answer, TimeSpan.FromSeconds(Math.Clamp(settings.AnswerCacheSeconds, 1, 900)), cancellation);
            return answer;
        }
        finally { await cache.ReleaseAsync(lockKey, lease); }
    }

    private async Task<RagAnswer?> ReadAnswerAsync(string key, long version, int[]? authors, CancellationToken token)
    {
        var answer = await cache.GetAsync<RagAnswer>(key, token);
        if (answer == null || answer.CorpusVersion != version || string.IsNullOrWhiteSpace(answer.Answer) || answer.Sources == null ||
            answer.Sources.Any(source => source == null || string.IsNullOrWhiteSpace(source.Id))) return null;
        var documents = await corpus.ResolveAsync(answer.Sources.Select(source => source.Id).ToArray(), authors, token);
        if (documents.Count != answer.Sources.Count || answer.Found && documents.Count == 0) return null;
        await CheckVersionAsync(version, token);
        var current = documents.ToDictionary(document => document.Id);
        var sources = answer.Sources.Select(source => current[source.Id]).Select(document =>
            new RagSource(document.Id, document.PostId, document.CommentId, document.Author, document.Text[..Math.Min(240, document.Text.Length)], $"/p/{document.PostId}")).ToArray();
        return answer with { Cached = true, Sources = sources };
    }
    private async Task CheckVersionAsync(long version, CancellationToken token)
    {
        if (await corpus.VersionAsync(token) != version) throw new RagChangedException();
    }
    private async Task<(string Id, int Count)> EnsureIndexAsync(string name, long version, CancellationToken token)
    {
        if (coordinator.TryGet(name, out var ready)) return ready;
        await coordinator.Gate.WaitAsync(token);
        try
        {
            if (coordinator.TryGet(name, out ready)) return ready;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(120));
            var documents = await corpus.ReadAsync(deadline.Token);
            await CheckVersionAsync(version, deadline.Token);
            var collection = await vectors.GetOrCreateAsync(name, deadline.Token);
            if (await vectors.CountAsync(collection, deadline.Token) != documents.Count)
            {
                foreach (var batch in documents.Chunk(32))
                {
                    var values = await embeddings.EmbedAsync(batch.Select(document => document.Author + "\n" + document.Text).ToArray(), "passage", null, deadline.Token);
                    await vectors.UpsertAsync(collection, batch, values, deadline.Token);
                }
            }
            await CheckVersionAsync(version, deadline.Token);
            coordinator.Ready(name, collection, documents.Count);
            try { await vectors.CleanupAsync(CollectionPrefix, name, deadline.Token); }
            catch (RagUnavailableException) { logger.LogDebug("Old search indexes could not be pruned."); }
            return (collection, documents.Count);
        }
        finally { coordinator.Gate.Release(); }
    }
}
