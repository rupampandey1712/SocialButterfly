using System.Security.Cryptography;
using System.Text;

namespace SocialMediaWeb.Services.Rag;

public sealed class EmbeddingOptions
{
    public string BaseUrl { get; set; } = "https://integrate.api.nvidia.com/v1";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "nvidia/nemotron-3.5-embed-1b";
    public int Dimensions { get; set; } = 2048;
    public int TimeoutSeconds { get; set; } = 30;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Model) &&
        Dimensions is >= 2 and <= 4096 && Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url) &&
        (url.Scheme == "https" || url.Scheme == "http" && url.IsLoopback) && string.IsNullOrEmpty(url.UserInfo) && string.IsNullOrEmpty(url.Query) && string.IsNullOrEmpty(url.Fragment);
    public string Identity => RagHash.Of($"{BaseUrl}|{Model}|{Dimensions}|chunk-v1")[..16];
}
public sealed class ChromaOptions { public string BaseUrl { get; set; } = "http://localhost:8001"; }
public sealed class RedisOptions { public string ConnectionString { get; set; } = "127.0.0.1:6380,abortConnect=false,connectTimeout=1500,syncTimeout=1500,asyncTimeout=1500"; }
public sealed class RagOptions
{
    public int MaxIndexedPosts { get; set; } = 1000;
    public int MaxIndexedComments { get; set; } = 3000;
    public int TopK { get; set; } = 6;
    public double MaxDistance { get; set; } = .65;
    public int AnswerCacheSeconds { get; set; } = 180;
    public int RetrievalCacheSeconds { get; set; } = 300;
}
public static class RagHash
{
    public static string Of(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
public sealed class RagUnavailableException(string dependency) : Exception($"{dependency} is unavailable. Please try again.");
public sealed class RagChangedException() : Exception("The feed changed while preparing your answer. Please try again.");
public sealed class RagBusyException() : Exception("This answer is already being prepared. Please try again shortly.");
