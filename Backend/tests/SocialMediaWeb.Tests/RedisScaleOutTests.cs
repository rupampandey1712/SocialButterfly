using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Hubs;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Caching;
using SocialMediaWeb.Services.Interfaces;
using StackExchange.Redis;

namespace SocialMediaWeb.Tests;

/// <summary>Redis outages must never block sign-in: the store falls back to memory and recovers.</summary>
public sealed class ResilientAbuseStoreTests
{
    [Fact]
    public async Task RedisOutage_FallsBackToMemory_LogsOnce_AndReturnsToRedisWhenItRecovers()
    {
        var redis = new FlakyStore();
        var memory = new MemoryAbuseStore(new MemoryCache(new MemoryCacheOptions()));
        var logger = new CountingLogger();
        var store = new ResilientAbuseStore(redis, memory, logger);

        redis.Down = true;
        Assert.Equal(1, await store.IncrementAsync("k", TimeSpan.FromMinutes(1)));
        Assert.Equal(2, await store.IncrementAsync("k", TimeSpan.FromMinutes(1)));
        Assert.True(await store.TryClaimAsync("pow", TimeSpan.FromMinutes(1)));
        Assert.False(await store.TryClaimAsync("pow", TimeSpan.FromMinutes(1)));
        Assert.Equal(1, logger.Warnings); // One warning per outage, not per call.

        redis.Down = false;
        Assert.Equal(42, await store.IncrementAsync("k", TimeSpan.FromMinutes(1)));
        Assert.Equal(1, logger.Informations);
    }

    [Fact]
    public async Task BotDefense_StillChallengesAttackers_WhileRedisIsDown()
    {
        var store = new ResilientAbuseStore(new FlakyStore { Down = true },
            new MemoryAbuseStore(new MemoryCache(new MemoryCacheOptions())), new CountingLogger());
        var defense = new BotDefense(store);
        for (var i = 0; i < 6; i++) await defense.RecordFailureAsync("10.1.1.1", "victim");
        Assert.True(await defense.RequiredDifficultyAsync("10.1.1.1", "victim") > 0);
    }

    private sealed class FlakyStore : IAbuseStore
    {
        public bool Down { get; set; }
        private Task<T> Run<T>(T value) => Down
            ? Task.FromException<T>(new RedisException("Redis is down (simulated)"))
            : Task.FromResult(value);
        public Task<long> IncrementAsync(string key, TimeSpan ttl) => Run(42L);
        public Task<long[]> GetCountsAsync(IReadOnlyList<string> keys) => Run(new long[keys.Count]);
        public Task AddToSetAsync(string key, string member, int maxMembers, TimeSpan ttl) => Run(true);
        public Task<long> GetSetSizeAsync(string key) => Run(0L);
        public Task SetFlagAsync(string key, TimeSpan ttl) => Run(true);
        public Task<bool> HasFlagAsync(string key) => Run(false);
        public Task DeleteAsync(IReadOnlyList<string> keys) => Run(true);
        public Task<bool> TryClaimAsync(string key, TimeSpan ttl) => Run(true);
    }

    private sealed class CountingLogger : ILogger<ResilientAbuseStore>
    {
        public int Warnings, Informations;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Warnings++;
            if (logLevel == LogLevel.Information) Informations++;
        }
    }
}

/// <summary>Runs only with a real Redis: set REDIS_TEST_CONNECTION (e.g. 127.0.0.1:6380).</summary>
public sealed class RedisFactAttribute : FactAttribute
{
    public static string? Connection => Environment.GetEnvironmentVariable("REDIS_TEST_CONNECTION");

    public RedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Connection)) Skip = "Set REDIS_TEST_CONNECTION to run tests against a real Redis.";
    }
}

/// <summary>
/// Two "replicas" = two independent service graphs with their own Redis connections, sharing only
/// the Redis server, exactly like two API containers.
/// </summary>
public sealed class RedisScaleOutTests
{
    private static RedisConnection NewConnection() => new($"{RedisFactAttribute.Connection},abortConnect=false");

    private static BotDefense NewReplica(RedisConnection connection) =>
        new(new ResilientAbuseStore(new RedisAbuseStore(connection),
            new MemoryAbuseStore(new MemoryCache(new MemoryCacheOptions())), NullLogger<ResilientAbuseStore>.Instance));

    private static ProofOfWork NewPow(RedisConnection connection) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["JWT:Secret"] = "shared-test-secret-with-enough-length-123" }).Build(),
        new RedisAbuseStore(connection));

    [RedisFact]
    public async Task FailuresSeenByOneReplica_ChallengeTheAttackerOnTheOther_AndSuccessResetsEverywhere()
    {
        await using var connectionA = NewConnection();
        await using var connectionB = NewConnection();
        var (replicaA, replicaB) = (NewReplica(connectionA), NewReplica(connectionB));
        var ip = $"203.0.113.{RandomNumberGenerator.GetInt32(1, 254)}-{Guid.NewGuid():N}";
        var account = $"victim-{Guid.NewGuid():N}";

        for (var i = 0; i < 6; i++) await (i % 2 == 0 ? replicaA : replicaB).RecordFailureAsync(ip, account);

        Assert.True(await replicaB.RequiredDifficultyAsync(ip, account) > 0);
        Assert.True(await replicaA.RequiredDifficultyAsync(ip, account) > 0);

        await replicaB.RecordSuccessAsync(ip, account);
        Assert.Equal(0, await replicaA.RequiredDifficultyAsync(ip, account));
    }

    [RedisFact]
    public async Task HoneypotFlag_IsShared_AndKeysExpire_AndHoldNoPlainIdentifiers()
    {
        await using var connectionA = NewConnection();
        await using var connectionB = NewConnection();
        var ip = $"198.51.100.{RandomNumberGenerator.GetInt32(1, 254)}-{Guid.NewGuid():N}";
        await NewReplica(connectionA).FlagBotAsync(ip);
        await NewReplica(connectionA).RecordFailureAsync(ip, "someone@example.com");

        Assert.Equal(BotDefense.MaxDifficulty, await NewReplica(connectionB).RequiredDifficultyAsync(ip, null));

        var server = (await connectionA.GetAsync()).GetServers().First();
        var keys = server.Keys(pattern: "sb:abuse:bot:*", pageSize: 1000).ToList();
        Assert.DoesNotContain(keys, key => key.ToString().Contains(ip) || key.ToString().Contains("someone@example.com"));
        var db = await connectionA.DatabaseAsync();
        foreach (var key in keys.Take(50))
        {
            var ttl = await db.KeyTimeToLiveAsync(key);
            Assert.True(ttl is { } value && value > TimeSpan.Zero && value <= BotDefense.Window + TimeSpan.FromMinutes(1), $"{key} has no TTL");
        }
    }

    [RedisFact]
    public async Task SolvedChallenge_CannotBeReplayedOnAnotherReplica_EvenConcurrently()
    {
        await using var connectionA = NewConnection();
        await using var connectionB = NewConnection();
        var (powA, powB) = (NewPow(connectionA), NewPow(connectionB));
        var proof = Solve(powA.Issue(8, "login"), 8);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => (i % 2 == 0 ? powA : powB).VerifyAsync(proof, 8, "login")));

        Assert.Single(attempts, accepted => accepted);
        Assert.False(await powB.VerifyAsync(proof, 8, "login"));
    }

    [RedisFact]
    public async Task ChatPush_FromOneReplica_ReachesAConnectionOnAnotherReplica()
    {
        await using var replicaA = new BackplaneHost();
        await using var replicaB = new BackplaneHost();
        var userId = RandomNumberGenerator.GetInt32(100_000, 900_000);
        await using var connection = await replicaA.ConnectAsync(userId);
        var received = new TaskCompletionSource<ChatMessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<ChatMessageDto>(nameof(IChatClient.MessageCreated), message => received.TrySetResult(message));

        var message = new ChatMessageDto { MessageId = Guid.NewGuid(), SenderId = userId + 1, ReceiverId = userId, Content = "Across replicas" };
        await replicaB.Services.GetRequiredService<IChatNotifier>().MessageCreatedAsync(message, receiverCanRead: true);

        var pushed = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Across replicas", pushed.Content);
        Assert.Equal(message.MessageId, pushed.MessageId);
    }

    private static string Solve(string challenge, int difficulty)
    {
        for (long nonce = 0; ; nonce++)
        {
            if (ProofOfWork.LeadingZeroBits(SHA256.HashData(Encoding.UTF8.GetBytes($"{challenge}:{nonce}"))) >= difficulty)
                return $"{challenge}:{nonce}";
        }
    }

    private sealed class BackplaneHost : WebApplicationFactory<Program>
    {
        private const string Key = "test-only-backplane-signing-key-at-least-32-characters";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            // Program.cs reads these while building the host; UseSetting makes them visible that early.
            builder.UseSetting("Redis:ConnectionString", $"{RedisFactAttribute.Connection},abortConnect=false");
            builder.UseSetting("SignalR:RedisBackplane", "true");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWT:Secret"] = Key, ["JWT:ValidIssuer"] = "backplane-tests", ["JWT:ValidAudience"] = "backplane-tests",
                ["Admin:Email"] = "", ["Database:ApplyMigrations"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
                services.RemoveAll<ApplicationDbContext>();
                services.AddScoped(_ => new ApplicationDbContext(options));
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
            });
        }

        public async Task<HubConnection> ConnectAsync(int userId)
        {
            using (var scope = Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Users.Add(new User { Id = userId, Email = $"user{userId}@test.com", EmailConfirmed = true });
                await db.SaveChangesAsync();
            }
            var token = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken("backplane-tests", "backplane-tests",
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, "User"), new Claim("session_version", "0")],
                expires: DateTime.UtcNow.AddMinutes(10),
                signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256)));
            var connection = new HubConnectionBuilder()
                .WithUrl($"https://localhost{ChatHub.Path}", options =>
                {
                    options.Transports = HttpTransportType.LongPolling;
                    options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                    options.Headers["Authorization"] = $"Bearer {token}";
                })
                .Build();
            await connection.StartAsync();
            return connection;
        }
    }
}
