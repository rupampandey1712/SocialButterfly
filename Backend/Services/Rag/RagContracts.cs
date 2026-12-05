using SocialMediaWeb.Dtos;

namespace SocialMediaWeb.Services.Rag;

public sealed record RagDocument(string Id, int PostId, int? CommentId, int PostAuthorId, string Author, string Text);
public sealed record RagMatch(string Id, double Distance);
public sealed record RagDraft(string Answer, IReadOnlyList<string> Citations, bool Found = true);
public sealed record CacheLease(bool Acquired, bool Available, string Token);
public interface IRagCache
{
    Task<T?> GetAsync<T>(string key, CancellationToken token) where T : class;
    Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken token) where T : class;
    Task<CacheLease> AcquireAsync(string key, TimeSpan ttl, CancellationToken token);
    Task ReleaseAsync(string key, CacheLease lease);
    Task<bool> IsAvailableAsync(CancellationToken token);
}
public interface ITextEmbeddings
{
    Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, string inputType, int? userId, CancellationToken token);
}
public interface IRagVectorStore
{
    Task<string> GetOrCreateAsync(string name, CancellationToken token);
    Task<int> CountAsync(string collection, CancellationToken token);
    Task UpsertAsync(string collection, IReadOnlyList<RagDocument> documents, float[][] embeddings, CancellationToken token);
    Task<IReadOnlyList<RagMatch>> SearchAsync(string collection, float[] embedding, int take, int[]? authorIds, CancellationToken token);
    Task CleanupAsync(string prefix, string keep, CancellationToken token);
    Task<bool> IsAvailableAsync(CancellationToken token);
}
public interface IRagAnswerGenerator
{
    Task<RagDraft> GenerateAsync(string question, IReadOnlyList<RagDocument> documents, CancellationToken token);
}
public interface IRagCorpus
{
    Task<long> VersionAsync(CancellationToken token);
    Task<IReadOnlyList<RagDocument>> ReadAsync(CancellationToken token);
    Task<int[]?> AuthorsAsync(int viewerId, string scope, CancellationToken token);
    Task<IReadOnlyList<RagDocument>> ResolveAsync(IReadOnlyList<string> ids, int[]? authorIds, CancellationToken token);
}
