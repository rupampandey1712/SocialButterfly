namespace SocialMediaWeb.Security
{
    /// <summary>
    /// Risk scoring for sign-in endpoints, designed so genuine users are not affected:
    /// - only FAILED attempts count (a successful login resets that IP/account);
    /// - no account lockout (that would let attackers lock real users out) — instead
    ///   suspicious traffic must solve an increasingly expensive proof-of-work;
    /// - signals: failures per IP, failures per account, many different usernames from
    ///   one IP (credential stuffing), honeypot hits, and a global failure surge
    ///   (distributed botnet) which turns on a light challenge for everyone.
    /// State lives in <see cref="IAbuseStore"/> (Redis, shared by all API replicas). IPs and
    /// account identifiers are stored only as SHA-256 hashes.
    /// </summary>
    public sealed class BotDefense
    {
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
        public static readonly TimeSpan AttackWindow = TimeSpan.FromMinutes(5);

        public const int FreeFailuresPerIp = 3;
        public const int FreeFailuresPerAccount = 3;
        public const int DistinctIdentifiersPerIp = 5;
        public const int GlobalFailuresForAttackMode = 100;
        public const int BaseDifficulty = 16;
        public const int MaxDifficulty = 22;

        // The global surge counter is kept in 10-second buckets: constant memory under attack.
        private const int BucketSeconds = 10;
        private const int MaxIdentifiersTracked = 50;

        private readonly IAbuseStore _store;
        private readonly TimeProvider _clock;

        public BotDefense(IAbuseStore store, TimeProvider? clock = null)
        {
            _store = store;
            _clock = clock ?? TimeProvider.System;
        }

        /// <summary>Required proof-of-work difficulty in bits; 0 means no challenge.</summary>
        public async Task<int> RequiredDifficultyAsync(string ip, string? accountKey)
        {
            var ipId = Hash(ip);
            var counters = accountKey == null ? [IpFailures(ipId)] : new[] { IpFailures(ipId), AccountFailures(Hash(accountKey)) };
            var countsTask = _store.GetCountsAsync(counters);
            var identifiersTask = _store.GetSetSizeAsync(IpIdentifiers(ipId));
            var flaggedTask = _store.HasFlagAsync(IpFlag(ipId));
            await Task.WhenAll(countsTask, identifiersTask, flaggedTask);
            var counts = countsTask.Result;

            var score = (int)Math.Max(counts[0] - FreeFailuresPerIp, 0);
            if (identifiersTask.Result > DistinctIdentifiersPerIp) score += 4;
            if (flaggedTask.Result) score += 10;
            if (accountKey != null) score += (int)Math.Max(counts[1] - FreeFailuresPerAccount, 0);

            if (score > 0)
            {
                return Math.Min(BaseDifficulty + score, MaxDifficulty);
            }

            return await IsUnderAttackAsync() ? BaseDifficulty : 0;
        }

        public async Task RecordFailureAsync(string ip, string? accountKey)
        {
            var ipId = Hash(ip);
            var bucket = Bucket(_clock.GetUtcNow());
            var writes = new List<Task>
            {
                _store.IncrementAsync(IpFailures(ipId), Window),
                _store.IncrementAsync(GlobalFailures(bucket), AttackWindow + TimeSpan.FromSeconds(BucketSeconds * 2))
            };
            if (accountKey != null)
            {
                var accountId = Hash(accountKey);
                writes.Add(_store.AddToSetAsync(IpIdentifiers(ipId), accountId, MaxIdentifiersTracked, Window));
                writes.Add(_store.IncrementAsync(AccountFailures(accountId), Window));
            }
            await Task.WhenAll(writes);
        }

        /// <summary>A genuine sign-in clears the history for that account and IP (unless the IP hit the honeypot).</summary>
        public async Task RecordSuccessAsync(string ip, string? accountKey)
        {
            var ipId = Hash(ip);
            var keys = new List<string>();
            if (accountKey != null) keys.Add(AccountFailures(Hash(accountKey)));
            if (!await _store.HasFlagAsync(IpFlag(ipId)))
            {
                keys.Add(IpFailures(ipId));
                keys.Add(IpIdentifiers(ipId));
            }
            if (keys.Count > 0) await _store.DeleteAsync(keys);
        }

        /// <summary>The hidden honeypot field was filled in: only automated form fillers do that.</summary>
        public Task FlagBotAsync(string ip) => _store.SetFlagAsync(IpFlag(Hash(ip)), Window);

        public async Task<bool> IsUnderAttackAsync()
        {
            var current = Bucket(_clock.GetUtcNow());
            var buckets = (int)(AttackWindow.TotalSeconds / BucketSeconds);
            var keys = Enumerable.Range(0, buckets).Select(offset => GlobalFailures(current - offset)).ToArray();
            return (await _store.GetCountsAsync(keys)).Sum() >= GlobalFailuresForAttackMode;
        }

        private static long Bucket(DateTimeOffset time) => time.ToUnixTimeSeconds() / BucketSeconds;
        private static string IpFailures(string ipId) => $"bot:ip:{ipId}:failures";
        private static string IpIdentifiers(string ipId) => $"bot:ip:{ipId}:identifiers";
        private static string IpFlag(string ipId) => $"bot:ip:{ipId}:flagged";
        private static string AccountFailures(string accountId) => $"bot:acct:{accountId}:failures";
        private static string GlobalFailures(long bucket) => $"bot:global:{bucket}";

        private static string Hash(string value) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)), 0, 16);

        public static string? AccountKey(string? identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier)) return null;
            var value = identifier.Trim().TrimStart('@').ToLowerInvariant();
            return value.Length > 256 ? value[..256] : value;
        }
    }
}
