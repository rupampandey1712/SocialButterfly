using System.Text.Json;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Services.Caching;
using StackExchange.Redis;

namespace SocialMediaWeb.Services.Rag;

public sealed class RedisRagCache : IRagCache, IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly RedisConnection connection;
    private readonly bool ownsConnection;
    private readonly ILogger<RedisRagCache> logger;

    /// <summary>Uses the API's shared Redis connection.</summary>
    public RedisRagCache(RedisConnection connection, ILogger<RedisRagCache> logger)
    {
        this.connection = connection;
        this.logger = logger;
    }

    /// <summary>Standalone (tests, tools): owns and disposes its own connection.</summary>
    public RedisRagCache(IOptions<RedisOptions> options, ILogger<RedisRagCache> logger)
        : this(new RedisConnection(options.Value.ConnectionString), logger) => ownsConnection = true;

    private Task<IDatabase> DatabaseAsync(CancellationToken token) => connection.DatabaseAsync(token);
    private void Unavailable(Exception error) => logger.LogDebug("Redis cache bypassed: {ErrorType}", error.GetType().Name);
    public async Task<T?> GetAsync<T>(string key, CancellationToken token) where T : class
    {
        try
        {
            var db = await DatabaseAsync(token);
            var value = await db.StringGetAsync(key).WaitAsync(token);
            return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<T>((string)value!, Json);
        }
        catch (Exception error) when (error is RedisException or TimeoutException or JsonException) { Unavailable(error); return null; }
    }
    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken token) where T : class
    {
        try { var db = await DatabaseAsync(token); await db.StringSetAsync(key, JsonSerializer.Serialize(value, Json), ttl).WaitAsync(token); }
        catch (Exception error) when (error is RedisException or TimeoutException) { Unavailable(error); }
    }
    public async Task<CacheLease> AcquireAsync(string key, TimeSpan ttl, CancellationToken token)
    {
        try
        {
            var db = await DatabaseAsync(token);
            var value = Guid.NewGuid().ToString("N");
            return new(await db.StringSetAsync(key, value, ttl, when: When.NotExists).WaitAsync(token), true, value);
        }
        catch (Exception error) when (error is RedisException or TimeoutException) { Unavailable(error); return new(false, false, ""); }
    }
    public async Task ReleaseAsync(string key, CacheLease lease)
    {
        if (!lease.Acquired) return;
        try
        {
            var db = await DatabaseAsync(CancellationToken.None);
            await db.ScriptEvaluateAsync("if redis.call('get', KEYS[1]) == ARGV[1] then return redis.call('del', KEYS[1]) else return 0 end", [new RedisKey(key)], [new RedisValue(lease.Token)]);
        }
        catch (Exception error) when (error is RedisException or TimeoutException) { Unavailable(error); }
    }
    public async Task<bool> IsAvailableAsync(CancellationToken token)
    {
        try { await (await DatabaseAsync(token)).PingAsync().WaitAsync(token); return true; }
        catch (Exception error) when (error is RedisException or TimeoutException) { return false; }
    }
    public async ValueTask DisposeAsync()
    {
        if (ownsConnection) await connection.DisposeAsync();
    }
}
