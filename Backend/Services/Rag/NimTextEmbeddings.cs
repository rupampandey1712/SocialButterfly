using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SocialMediaWeb.Services.Rag;

public sealed class NimTextEmbeddings(HttpClient http, IOptions<EmbeddingOptions> options, IRagCache cache) : ITextEmbeddings
{
    public async Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, string inputType, int? userId, CancellationToken token)
    {
        var config = options.Value;
        if (!config.IsConfigured) throw new RagUnavailableException("Text embeddings");
        if (inputType is not ("query" or "passage")) throw new ArgumentException("Invalid embedding input type.");
        var vectors = new float[texts.Count][];
        var missing = new List<int>();
        var keys = texts.Select(text => $"sb:rag:embed:{config.Identity}:{inputType}:{userId}:{RagHash.Of(text)}").ToArray();
        for (var i = 0; i < texts.Count; i++)
        {
            var cached = await cache.GetAsync<float[]>(keys[i], token);
            if (Valid(cached, config.Dimensions)) vectors[i] = cached!; else missing.Add(i);
        }
        foreach (var batch in missing.Chunk(32))
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(config.TimeoutSeconds, 5, 60)));
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, config.BaseUrl.TrimEnd('/') + "/embeddings");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
                request.Content = JsonContent.Create(new { model = config.Model, input = batch.Select(index => texts[index]).ToArray(), input_type = inputType, encoding_format = "float", truncate = "END" });
                using var response = await http.SendAsync(request, deadline.Token);
                if (!response.IsSuccessStatusCode) throw new RagUnavailableException("Text embeddings");
                using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(deadline.Token), cancellationToken: deadline.Token);
                var data = body.RootElement.GetProperty("data").EnumerateArray().ToArray();
                if (data.Length != batch.Length) throw new JsonException();
                var assigned = new HashSet<int>();
                foreach (var item in data)
                {
                    var index = item.GetProperty("index").GetInt32();
                    if (index < 0 || index >= batch.Length || !assigned.Add(index)) throw new JsonException();
                    var vector = item.GetProperty("embedding").EnumerateArray().Select(value => value.GetSingle()).ToArray();
                    if (!Valid(vector, config.Dimensions)) throw new JsonException();
                    vectors[batch[index]] = vector;
                    await cache.SetAsync(keys[batch[index]], vector, TimeSpan.FromHours(24), token);
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new RagUnavailableException("Text embeddings"); }
            catch (Exception error) when (error is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { throw new RagUnavailableException("Text embeddings"); }
        }
        return vectors;
    }
    private static bool Valid(float[]? vector, int dimensions) => vector?.Length == dimensions && vector.All(float.IsFinite) && vector.Any(value => value != 0);
}
