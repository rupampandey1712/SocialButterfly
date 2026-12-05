using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Caching;
using StackExchange.Redis;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Services.Classes;

public sealed class PrivacyMaintenanceService(IServiceScopeFactory scopes, ILogger<PrivacyMaintenanceService> logger, RedisConnection? redis = null) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!await TryLeaseAsync()) continue; // Another API replica runs this pass.
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { logger.LogWarning("Privacy maintenance is unavailable; durable erasure tasks will retry."); }
        }
    }

    /// <summary>
    /// With several API replicas only one runs each pass (they would otherwise race on the same
    /// rows). The lease expires before the next tick, so a stopped replica never blocks the job.
    /// Without Redis every replica runs it: the work is retried and safe to repeat.
    /// </summary>
    private async Task<bool> TryLeaseAsync()
    {
        if (redis == null) return true;
        try
        {
            var db = await redis.DatabaseAsync();
            return await db.StringSetAsync("sb:lock:privacy-maintenance", Environment.MachineName, Interval - TimeSpan.FromSeconds(5), When.NotExists);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException) { return true; }
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var blobs = scope.ServiceProvider.GetRequiredService<IBlobStorageService>();
        var files = scope.ServiceProvider.GetRequiredService<IAttachmentFiles>();
        var now = DateTime.UtcNow;
        foreach (var item in await db.MediaErasures.Where(e => e.NextAttemptAt <= now).OrderBy(e => e.Id).Take(100).ToListAsync(ct))
        {
            try
            {
                if (item.Container == "private-attachments") await files.DeleteAsync(item.Path, ct);
                else await blobs.DeleteAsync(item.Path, item.Container);
                db.MediaErasures.Remove(item);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { item.Attempts++; item.NextAttemptAt = now.AddMinutes(Math.Min(60, Math.Max(1, item.Attempts * 2))); }
        }
        var expired = db.RetainedRecords.Where(r => r.ExpiresAt <= now).OrderBy(r => r.ExpiresAt).Take(500);
        if (db.Database.IsRelational()) await expired.ExecuteDeleteAsync(ct);
        else db.RetainedRecords.RemoveRange(await expired.ToListAsync(ct));
        // Unused guardian onboarding records are not retained indefinitely.
        var expiry = now.AddDays(-30);
        db.GuardianConsents.RemoveRange(await db.GuardianConsents.Where(g => g.CreatedAt < expiry && !db.Users.Any(u => u.GuardianConsentId == g.Id)).ToListAsync(ct));
        db.VerificationCodes.RemoveRange(await db.VerificationCodes.Where(v => v.ExpiresAt < now.AddDays(-1)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }
}
