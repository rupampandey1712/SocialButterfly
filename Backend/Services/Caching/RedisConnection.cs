using StackExchange.Redis;

namespace SocialMediaWeb.Services.Caching;

/// <summary>
/// The one Redis connection for the API process: the RAG cache, sign-in abuse state and the SignalR
/// backplane all share it (a multiplexer is designed to be shared). It never blocks startup or
/// requests when Redis is down: commands fail fast and callers degrade (see each caller).
/// </summary>
public sealed class RedisConnection : IAsyncDisposable
{
    private readonly Lazy<Task<ConnectionMultiplexer>> _connection;

    public RedisConnection(string connectionString)
    {
        _connection = new(() =>
        {
            var config = ConfigurationOptions.Parse(connectionString);
            config.AbortOnConnectFail = false; // Keep reconnecting in the background.
            config.ConnectRetry = 0;
            config.BacklogPolicy = BacklogPolicy.FailFast; // Fail at once while disconnected; never queue.
            return ConnectionMultiplexer.ConnectAsync(config);
        });
    }

    public Task<ConnectionMultiplexer> GetAsync() => _connection.Value;

    public async Task<IDatabase> DatabaseAsync(CancellationToken cancellationToken = default) =>
        (await _connection.Value.WaitAsync(cancellationToken)).GetDatabase();

    public async ValueTask DisposeAsync()
    {
        if (!_connection.IsValueCreated) return;
        try { await (await _connection.Value).DisposeAsync(); }
        catch (RedisException) { }
    }
}
