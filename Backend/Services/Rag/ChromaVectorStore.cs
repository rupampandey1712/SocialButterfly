using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SocialMediaWeb.Services.Rag;

public sealed class ChromaVectorStore(HttpClient http, IOptions<ChromaOptions> options) : IRagVectorStore
{
    private const string Collections = "/api/v2/tenants/default_tenant/databases/default_database/collections";
    private string Url(string path) => options.Value.BaseUrl.TrimEnd('/') + path;
    private static T Read<T>(JsonDocument json, Func<JsonElement, T> read)
    {
        try { return read(json.RootElement); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        { throw new RagUnavailableException("Post search"); }
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? payload, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(method, Url(path));
            if (payload != null) request.Content = JsonContent.Create(payload);
            using var response = await http.SendAsync(request, token);
            if (!response.IsSuccessStatusCode) throw new RagUnavailableException("Post search");
            var text = await response.Content.ReadAsStringAsync(token);
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "null" : text);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new RagUnavailableException("Post search"); }
        catch (Exception error) when (error is HttpRequestException or JsonException) { throw new RagUnavailableException("Post search"); }
    }
    public async Task<string> GetOrCreateAsync(string name, CancellationToken token)
    {
        using var json = await SendAsync(HttpMethod.Post, Collections, new { name, get_or_create = true, configuration = new { hnsw = new { space = "cosine" } } }, token);
        return Read(json, root => root.GetProperty("id").GetString()) is { Length: > 0 } id ? id : throw new RagUnavailableException("Post search");
    }
    public async Task<int> CountAsync(string collection, CancellationToken token)
    {
        using var json = await SendAsync(HttpMethod.Get, $"{Collections}/{Uri.EscapeDataString(collection)}/count", null, token);
        var count = Read(json, root => root.GetInt32());
        return count >= 0 ? count : throw new RagUnavailableException("Post search");
    }
    public async Task UpsertAsync(string collection, IReadOnlyList<RagDocument> documents, float[][] embeddings, CancellationToken token)
    {
        using var json = await SendAsync(HttpMethod.Post, $"{Collections}/{Uri.EscapeDataString(collection)}/upsert", new
        {
            ids = documents.Select(document => document.Id).ToArray(), embeddings,
            documents = documents.Select(document => document.Text).ToArray(),
            metadatas = documents.Select(document => new { post_id = document.PostId, post_author_id = document.PostAuthorId }).ToArray()
        }, token);
    }
    public async Task<IReadOnlyList<RagMatch>> SearchAsync(string collection, float[] embedding, int take, int[]? authorIds, CancellationToken token)
    {
        var body = new Dictionary<string, object> { ["query_embeddings"] = new[] { embedding }, ["n_results"] = take, ["include"] = new[] { "distances" } };
        if (authorIds != null) body["where"] = new Dictionary<string, object> { ["post_author_id"] = new Dictionary<string, object> { ["$in"] = authorIds } };
        using var json = await SendAsync(HttpMethod.Post, $"{Collections}/{Uri.EscapeDataString(collection)}/query", body, token);
        var ids = Read(json, root => root.GetProperty("ids")[0].EnumerateArray().Select(value => value.GetString()!).ToArray());
        var distances = Read(json, root => root.GetProperty("distances")[0].EnumerateArray().Select(value => value.GetDouble()).ToArray());
        if (ids.Length != distances.Length || ids.Any(string.IsNullOrWhiteSpace) || distances.Any(distance => !double.IsFinite(distance))) throw new RagUnavailableException("Post search");
        return ids.Select((id, index) => new RagMatch(id, distances[index])).ToArray();
    }
    public async Task CleanupAsync(string prefix, string keep, CancellationToken token)
    {
        using var json = await SendAsync(HttpMethod.Get, Collections + "?limit=1000", null, token);
        var old = Read(json, root => root.EnumerateArray().Select(value => value.GetProperty("name").GetString() ?? "").ToArray())
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name != keep)
            .OrderByDescending(name => long.TryParse(name[prefix.Length..], out var version) ? version : 0).Skip(2).ToArray();
        foreach (var item in old)
        {
            // Chroma 1.3.5 resolves DELETE by name despite its OpenAPI parameter being called collection_id.
            using var deleted = await SendAsync(HttpMethod.Delete, Collections + "/" + Uri.EscapeDataString(item), null, token);
        }
    }
    public async Task<bool> IsAvailableAsync(CancellationToken token)
    {
        try { using var response = await SendAsync(HttpMethod.Get, "/api/v2/heartbeat", null, token); return true; }
        catch (RagUnavailableException) { return false; }
    }
}
