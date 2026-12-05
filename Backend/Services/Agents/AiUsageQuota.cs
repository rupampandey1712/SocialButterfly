using System.Globalization;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Security;

namespace SocialMediaWeb.Services.Agents;

/// <summary>
/// Daily caps on paid model calls, per member and in total. Counters live in the shared abuse store
/// (Redis, falling back to per-instance memory), keyed by UTC day. Calls are charged before they are
/// made and never refunded: a failed provider call is still billed.
/// </summary>
public sealed class AiUsageQuota(IAbuseStore store, IOptions<GenAiOptions> options, TimeProvider? clock = null)
{
    private static readonly TimeSpan KeyLifetime = TimeSpan.FromHours(25);

    /// <summary>Model calls a writing request makes, including its safety check.</summary>
    public int CostOf(int generationCalls) => generationCalls + (options.Value.Safety.Enabled ? 1 : 0);

    public async Task ConsumeAsync(int userId, int calls, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var settings = options.Value;
        // Unconfigured generation makes no calls and returns 503 on its own.
        if (!settings.IsConfigured || calls <= 0) return;
        var perUser = Math.Max(0, settings.Quota.DailyCallsPerUser);
        var total = Math.Max(0, settings.Quota.DailyCallsTotal);
        if (perUser == 0 && total == 0) return;

        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var day = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var userKey = $"ai-quota:user:{userId}:{day}";
        var totalKey = $"ai-quota:total:{day}";
        var retryAfter = (int)Math.Ceiling((now.UtcDateTime.Date.AddDays(1) - now.UtcDateTime).TotalSeconds);

        // Check, then charge. Concurrent requests can overshoot by one request; the per-minute
        // "ai" rate limit bounds that.
        var counts = await store.GetCountsAsync([userKey, totalKey]);
        if (perUser > 0 && counts[0] + calls > perUser)
            throw new GenAiQuotaExceededException(
                "You've reached today's limit for AI features. It resets at midnight UTC.", retryAfter);
        if (total > 0 && counts[1] + calls > total)
            throw new GenAiQuotaExceededException(
                "AI features have reached today's usage limit. Please try again tomorrow.", retryAfter);

        await store.IncrementByAsync(userKey, calls, KeyLifetime);
        await store.IncrementByAsync(totalKey, calls, KeyLifetime);
    }
}
