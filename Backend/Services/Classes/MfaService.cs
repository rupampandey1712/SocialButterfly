using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;

namespace SocialMediaWeb.Services.Classes;

/// <summary>
/// Authenticator-app MFA with one-time recovery codes. Setup is two-step: <see cref="BeginSetupAsync"/>
/// stores a new (not yet active) secret, and <see cref="EnableAsync"/> turns it on only after the member
/// proves their app produces correct codes, so nobody locks themselves out with a mistyped secret.
/// </summary>
public sealed class MfaService
{
    public const string Issuer = "SocialButterfly";
    public const int RecoveryCodeCount = 10;
    private const string RecoveryAlphabet = "abcdefghjkmnpqrstuvwxyz23456789"; // No 0/o, 1/l/i.

    private readonly ApplicationDbContext _context;
    private readonly MfaSecretProtector _protector;
    private readonly IAbuseStore _claims;
    private readonly TimeProvider _clock;

    public MfaService(ApplicationDbContext context, MfaSecretProtector protector, IAbuseStore claims, TimeProvider? clock = null)
    {
        _context = context;
        _protector = protector;
        _claims = claims;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<MfaStatusDto> GetStatusAsync(int userId)
    {
        var user = await FindAsync(userId);
        return new MfaStatusDto
        {
            Enabled = user.MfaEnabled,
            EnabledAt = user.MfaEnabledAt,
            RecoveryCodesRemaining = user.MfaEnabled ? await _context.MfaRecoveryCodes.CountAsync(c => c.UserId == userId && c.UsedAt == null) : 0
        };
    }

    public async Task<MfaSetupDto> BeginSetupAsync(int userId)
    {
        var user = await FindAsync(userId);
        if (user.MfaEnabled) throw new InvalidOperationException("Two-factor authentication is already on. Turn it off first to set up a new app.");
        var secret = Totp.NewSecret();
        user.TotpSecretProtected = _protector.Protect(secret);
        user.TotpLastUsedStep = null;
        await _context.SaveChangesAsync();
        var account = user.Email ?? user.Username ?? $"member-{user.Id}";
        return new MfaSetupDto { Secret = Base32.Encode(secret), ProvisioningUri = Totp.ProvisioningUri(secret, Issuer, account) };
    }

    /// <summary>Turns MFA on after a correct code from the new app. Returns the recovery codes (shown once).</summary>
    public async Task<IReadOnlyList<string>> EnableAsync(int userId, string? code)
    {
        var user = await FindAsync(userId);
        if (user.MfaEnabled) throw new InvalidOperationException("Two-factor authentication is already on.");
        var secret = _protector.Unprotect(user.TotpSecretProtected)
            ?? throw new InvalidOperationException("Start the setup again to get a new QR code.");
        var step = Totp.Verify(secret, code, _clock.GetUtcNow(), user.TotpLastUsedStep)
            ?? throw new UnauthorizedAccessException("That code isn't right. Check the time on your phone and try the newest code.");
        user.TotpLastUsedStep = step;
        user.MfaEnabled = true;
        user.MfaEnabledAt = _clock.GetUtcNow().UtcDateTime;
        // Other signed-in devices must sign in again with the second factor.
        user.SessionVersion++;
        var codes = ReplaceRecoveryCodes(user.Id);
        await _context.SaveChangesAsync();
        return codes;
    }

    public async Task DisableAsync(int userId, string? code)
    {
        var user = await FindAsync(userId);
        if (!user.MfaEnabled) return;
        if (!await VerifySecondFactorAsync(user, code))
            throw new UnauthorizedAccessException("Enter a current authenticator code or a recovery code to turn this off.");
        user.MfaEnabled = false;
        user.MfaEnabledAt = null;
        user.TotpSecretProtected = null;
        user.TotpLastUsedStep = null;
        _context.MfaRecoveryCodes.RemoveRange(_context.MfaRecoveryCodes.Where(c => c.UserId == user.Id));
        user.SessionVersion++;
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<string>> RegenerateRecoveryCodesAsync(int userId, string? code)
    {
        var user = await FindAsync(userId);
        if (!user.MfaEnabled) throw new InvalidOperationException("Turn on two-factor authentication first.");
        if (!await VerifySecondFactorAsync(user, code))
            throw new UnauthorizedAccessException("Enter a current authenticator code or a recovery code.");
        var codes = ReplaceRecoveryCodes(user.Id);
        await _context.SaveChangesAsync();
        return codes;
    }

    /// <summary>
    /// Checks an authenticator code (never accepted twice) or an unused recovery code (consumed).
    /// Each accepted code is also claimed atomically in the shared store, so two parallel requests on
    /// any replicas can't both use it.
    /// </summary>
    public async Task<bool> VerifySecondFactorAsync(User user, string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 32) return false;
        var secret = _protector.Unprotect(user.TotpSecretProtected);
        if (secret != null && Totp.Verify(secret, code, _clock.GetUtcNow(), user.TotpLastUsedStep) is { } step)
        {
            if (!await _claims.TryClaimAsync($"mfa-step:{user.Id}:{step}", TimeSpan.FromMinutes(3))) return false;
            user.TotpLastUsedStep = step;
            await _context.SaveChangesAsync();
            return true;
        }

        var hash = HashRecoveryCode(code);
        var recovery = await _context.MfaRecoveryCodes.FirstOrDefaultAsync(c => c.UserId == user.Id && c.CodeHash == hash && c.UsedAt == null);
        if (recovery == null || !await _claims.TryClaimAsync($"mfa-recovery:{recovery.Id}", TimeSpan.FromDays(1))) return false;
        recovery.UsedAt = _clock.GetUtcNow().UtcDateTime;
        await _context.SaveChangesAsync();
        return true;
    }

    public static string HashRecoveryCode(string code)
    {
        var normalized = new string(code.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    /// <summary>Queues the swap of all recovery codes for new ones; the caller saves.</summary>
    private IReadOnlyList<string> ReplaceRecoveryCodes(int userId)
    {
        _context.MfaRecoveryCodes.RemoveRange(_context.MfaRecoveryCodes.Where(c => c.UserId == userId));
        var codes = Enumerable.Range(0, RecoveryCodeCount).Select(_ => NewRecoveryCode()).ToList();
        _context.MfaRecoveryCodes.AddRange(codes.Select(c => new MfaRecoveryCode { UserId = userId, CodeHash = HashRecoveryCode(c) }));
        return codes;
    }

    private static string NewRecoveryCode()
    {
        // 10 characters from a 31-symbol alphabet: about 50 bits, shown as xxxxx-xxxxx.
        var chars = Enumerable.Range(0, 10).Select(_ => RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)]).ToArray();
        return $"{new string(chars, 0, 5)}-{new string(chars, 5, 5)}";
    }

    private async Task<User> FindAsync(int userId) =>
        await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted)
        ?? throw new KeyNotFoundException("User cannot be found");
}
