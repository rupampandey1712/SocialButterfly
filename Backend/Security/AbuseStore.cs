using Microsoft.Extensions.Caching.Memory;
using SocialMediaWeb.Services.Caching;
using StackExchange.Redis;

namespace SocialMediaWeb.Security
{
    /// <summary>
    /// Short-lived counters and flags for sign-in abuse defence (<see cref="BotDefense"/>) and
    /// single-use proof-of-work challenges (<see cref="ProofOfWork"/>). Redis makes this state
    /// shared by every API replica, so an attacker can't reset their score or replay a solved
    /// challenge by landing on another instance.
    /// </summary>
    public interface IAbuseStore
    {
        /// <summary>Adds one and (re)starts the key's time-to-live. Returns the new value.</summary>
        Task<long> IncrementAsync(string key, TimeSpan ttl);

        /// <summary>Adds <paramref name="amount"/> and (re)starts the key's time-to-live. Returns the new value.</summary>
        async Task<long> IncrementByAsync(string key, long amount, TimeSpan ttl)
        {
            var value = 0L;
            for (var i = 0L; i < amount; i++) value = await IncrementAsync(key, ttl);
            return value;
        }

        /// <summary>Current counter values; 0 for missing keys.</summary>
        Task<long[]> GetCountsAsync(IReadOnlyList<string> keys);

        /// <summary>Adds a member while the set has at most <paramref name="maxMembers"/>; (re)starts the TTL.</summary>
        Task AddToSetAsync(string key, string member, int maxMembers, TimeSpan ttl);

        Task<long> GetSetSizeAsync(string key);

        Task SetFlagAsync(string key, TimeSpan ttl);

        Task<bool> HasFlagAsync(string key);

        Task DeleteAsync(IReadOnlyList<string> keys);

        /// <summary>Atomically claims a key; true only for the first caller while it lives.</summary>
        Task<bool> TryClaimAsync(string key, TimeSpan ttl);
    }

    /// <summary>Per-process state: used in tests and as the fallback while Redis is unreachable.</summary>
    public sealed class MemoryAbuseStore : IAbuseStore
    {
        private readonly IMemoryCache _cache;
        private readonly object _gate = new();

        public MemoryAbuseStore(IMemoryCache cache) => _cache = cache;

        private sealed class Counter { public long Value; }

        public Task<long> IncrementAsync(string key, TimeSpan ttl)
        {
            Counter counter;
            lock (_gate)
            {
                counter = _cache.GetOrCreate(key, entry => { entry.SlidingExpiration = ttl; return new Counter(); })!;
            }
            return Task.FromResult(Interlocked.Increment(ref counter.Value));
        }

        public Task<long> IncrementByAsync(string key, long amount, TimeSpan ttl)
        {
            Counter counter;
            lock (_gate)
            {
                counter = _cache.GetOrCreate(key, entry => { entry.SlidingExpiration = ttl; return new Counter(); })!;
            }
            return Task.FromResult(Interlocked.Add(ref counter.Value, amount));
        }

        public Task<long[]> GetCountsAsync(IReadOnlyList<string> keys) =>
            Task.FromResult(keys.Select(key => _cache.TryGetValue(key, out Counter? counter) ? Interlocked.Read(ref counter!.Value) : 0).ToArray());

        public Task AddToSetAsync(string key, string member, int maxMembers, TimeSpan ttl)
        {
            HashSet<string> set;
            lock (_gate)
            {
                set = _cache.GetOrCreate(key, entry => { entry.SlidingExpiration = ttl; return new HashSet<string>(); })!;
            }
            lock (set)
            {
                if (set.Count <= maxMembers) set.Add(member);
            }
            return Task.CompletedTask;
        }

        public Task<long> GetSetSizeAsync(string key)
        {
            if (!_cache.TryGetValue(key, out HashSet<string>? set)) return Task.FromResult(0L);
            lock (set!) return Task.FromResult((long)set.Count);
        }

        public Task SetFlagAsync(string key, TimeSpan ttl)
        {
            _cache.Set(key, true, new MemoryCacheEntryOptions { SlidingExpiration = ttl });
            return Task.CompletedTask;
        }

        public Task<bool> HasFlagAsync(string key) => Task.FromResult(_cache.TryGetValue(key, out _));

        public Task DeleteAsync(IReadOnlyList<string> keys)
        {
            foreach (var key in keys) _cache.Remove(key);
            return Task.CompletedTask;
        }

        public Task<bool> TryClaimAsync(string key, TimeSpan ttl)
        {
            lock (_gate)
            {
                if (_cache.TryGetValue(key, out _)) return Task.FromResult(false);
                _cache.Set(key, true, ttl);
                return Task.FromResult(true);
            }
        }
    }

    /// <summary>Shared state in Redis. Every write sets a TTL, so nothing outlives its window.</summary>
    public sealed class RedisAbuseStore : IAbuseStore
    {
        private const string Prefix = "sb:abuse:";
        private const string IncrementScript =
            "local value = redis.call('INCR', KEYS[1]) redis.call('PEXPIRE', KEYS[1], ARGV[1]) return value";
        private const string IncrementByScript =
            "local value = redis.call('INCRBY', KEYS[1], ARGV[2]) redis.call('PEXPIRE', KEYS[1], ARGV[1]) return value";
        private const string AddToSetScript =
            "if redis.call('SCARD', KEYS[1]) <= tonumber(ARGV[2]) then redis.call('SADD', KEYS[1], ARGV[1]) end " +
            "redis.call('PEXPIRE', KEYS[1], ARGV[3]) return 1";

        private readonly RedisConnection _redis;

        public RedisAbuseStore(RedisConnection redis) => _redis = redis;

        private static RedisKey Key(string key) => Prefix + key;
        private static long Ms(TimeSpan ttl) => (long)Math.Ceiling(ttl.TotalMilliseconds);

        public async Task<long> IncrementAsync(string key, TimeSpan ttl)
        {
            var db = await _redis.DatabaseAsync();
            return (long)await db.ScriptEvaluateAsync(IncrementScript, [Key(key)], [Ms(ttl)]);
        }

        public async Task<long> IncrementByAsync(string key, long amount, TimeSpan ttl)
        {
            var db = await _redis.DatabaseAsync();
            return (long)await db.ScriptEvaluateAsync(IncrementByScript, [Key(key)], [Ms(ttl), amount]);
        }

        public async Task<long[]> GetCountsAsync(IReadOnlyList<string> keys)
        {
            var db = await _redis.DatabaseAsync();
            // One key per command: works on clustered Redis (no cross-slot MGET) and is still pipelined.
            var values = await Task.WhenAll(keys.Select(key => db.StringGetAsync(Key(key))));
            return values.Select(value => value.TryParse(out long count) ? count : 0).ToArray();
        }

        public async Task AddToSetAsync(string key, string member, int maxMembers, TimeSpan ttl)
        {
            var db = await _redis.DatabaseAsync();
            await db.ScriptEvaluateAsync(AddToSetScript, [Key(key)], [member, maxMembers, Ms(ttl)]);
        }

        public async Task<long> GetSetSizeAsync(string key) =>
            await (await _redis.DatabaseAsync()).SetLengthAsync(Key(key));

        public async Task SetFlagAsync(string key, TimeSpan ttl) =>
            await (await _redis.DatabaseAsync()).StringSetAsync(Key(key), 1, ttl);

        public async Task<bool> HasFlagAsync(string key) =>
            await (await _redis.DatabaseAsync()).KeyExistsAsync(Key(key));

        public async Task DeleteAsync(IReadOnlyList<string> keys)
        {
            var db = await _redis.DatabaseAsync();
            await Task.WhenAll(keys.Select(key => db.KeyDeleteAsync(Key(key))));
        }

        public async Task<bool> TryClaimAsync(string key, TimeSpan ttl) =>
            await (await _redis.DatabaseAsync()).StringSetAsync(Key(key), 1, ttl, When.NotExists);
    }

    /// <summary>
    /// Redis first; per-instance memory while Redis is unreachable, so sign-in keeps working
    /// (protection is then per replica until Redis returns). Logs once per outage, not per call.
    /// </summary>
    public sealed class ResilientAbuseStore : IAbuseStore
    {
        private readonly IAbuseStore _primary;
        private readonly IAbuseStore _fallback;
        private readonly ILogger<ResilientAbuseStore> _logger;
        private int _degraded;

        public ResilientAbuseStore(IAbuseStore primary, IAbuseStore fallback, ILogger<ResilientAbuseStore> logger)
        {
            _primary = primary;
            _fallback = fallback;
            _logger = logger;
        }

        private async Task<T> RunAsync<T>(Func<IAbuseStore, Task<T>> operation)
        {
            try
            {
                var result = await operation(_primary);
                if (Interlocked.Exchange(ref _degraded, 0) == 1)
                    _logger.LogInformation("Redis is reachable again; sign-in abuse state is shared across instances.");
                return result;
            }
            catch (Exception exception) when (exception is RedisException or TimeoutException)
            {
                if (Interlocked.Exchange(ref _degraded, 1) == 0)
                    _logger.LogWarning(exception, "Redis is unreachable; sign-in abuse state falls back to this instance's memory.");
                return await operation(_fallback);
            }
        }

        private Task RunAsync(Func<IAbuseStore, Task> operation) =>
            RunAsync(async store => { await operation(store); return true; });

        public Task<long> IncrementAsync(string key, TimeSpan ttl) => RunAsync(store => store.IncrementAsync(key, ttl));
        public Task<long> IncrementByAsync(string key, long amount, TimeSpan ttl) => RunAsync(store => store.IncrementByAsync(key, amount, ttl));
        public Task<long[]> GetCountsAsync(IReadOnlyList<string> keys) => RunAsync(store => store.GetCountsAsync(keys));
        public Task AddToSetAsync(string key, string member, int maxMembers, TimeSpan ttl) => RunAsync(store => store.AddToSetAsync(key, member, maxMembers, ttl));
        public Task<long> GetSetSizeAsync(string key) => RunAsync(store => store.GetSetSizeAsync(key));
        public Task SetFlagAsync(string key, TimeSpan ttl) => RunAsync(store => store.SetFlagAsync(key, ttl));
        public Task<bool> HasFlagAsync(string key) => RunAsync(store => store.HasFlagAsync(key));
        public Task DeleteAsync(IReadOnlyList<string> keys) => RunAsync(store => store.DeleteAsync(keys));
        public Task<bool> TryClaimAsync(string key, TimeSpan ttl) => RunAsync(store => store.TryClaimAsync(key, ttl));
    }
}
