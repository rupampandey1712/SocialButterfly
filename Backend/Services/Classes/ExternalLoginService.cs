using Microsoft.EntityFrameworkCore;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;

namespace SocialMediaWeb.Services.Classes;

public enum ExternalOutcomeKind
{
    /// <summary>Known identity (or a provider-verified email match): sign this user in.</summary>
    SignIn,
    /// <summary>No account yet: finish sign-up (birthday, username, terms).</summary>
    SignUpRequired,
    /// <summary>An account has this email, but the provider didn't verify it: sign in, then connect.</summary>
    LinkRequired,
    Linked,
    AlreadyLinked,
    /// <summary>This provider identity belongs to a different account.</summary>
    LinkedElsewhere,
    /// <summary>The account already has a different identity from this provider.</summary>
    ProviderAlreadyLinked,
    AccountUnavailable
}

public sealed record ExternalOutcome(ExternalOutcomeKind Kind, User? User = null);

/// <summary>
/// Matches social identities to accounts. Accounts are only ever joined through an address the
/// provider verified, never through an unverified email, so nobody can take over an account by
/// creating a social profile with someone else's address.
/// </summary>
public sealed class ExternalLoginService
{
    private readonly ApplicationDbContext _context;

    public ExternalLoginService(ApplicationDbContext context) => _context = context;

    public async Task<ExternalOutcome> SignInAsync(ExternalIdentity identity)
    {
        var link = await _context.ExternalLogins.Include(l => l.User)
            .FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.ProviderKey);
        if (link != null)
            return link.User is { IsDeleted: false } linked ? new(ExternalOutcomeKind.SignIn, linked) : new(ExternalOutcomeKind.AccountUnavailable);

        var email = IdentityRules.NormalizeEmail(identity.Email);
        if (email == null) return new(ExternalOutcomeKind.SignUpRequired);
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email && !u.IsDeleted);
        if (user == null) return new(ExternalOutcomeKind.SignUpRequired);

        if (!identity.EmailVerified ||
            await _context.ExternalLogins.AnyAsync(l => l.UserId == user.Id && l.Provider == identity.Provider))
            return new(ExternalOutcomeKind.LinkRequired, user);

        if (!user.EmailConfirmed)
        {
            // Someone registered this address without ever proving they own it; the provider just
            // proved the real owner. Drop that unproven password and its sessions, so a squatter who
            // pre-registered the address can't keep a way into the owner's account.
            user.PasswordHash = null;
            user.EmailConfirmed = true;
            user.SessionVersion++;
        }
        _context.ExternalLogins.Add(new ExternalLogin { UserId = user.Id, Provider = identity.Provider, ProviderKey = identity.ProviderKey, Email = identity.Email });
        await _context.SaveChangesAsync();
        return new(ExternalOutcomeKind.SignIn, user);
    }

    /// <summary>Connects a provider to the signed-in account (from Settings).</summary>
    public async Task<ExternalOutcome> LinkAsync(int userId, ExternalIdentity identity)
    {
        var existing = await _context.ExternalLogins.FirstOrDefaultAsync(l => l.Provider == identity.Provider && l.ProviderKey == identity.ProviderKey);
        if (existing != null)
            return new(existing.UserId == userId ? ExternalOutcomeKind.AlreadyLinked : ExternalOutcomeKind.LinkedElsewhere);
        if (await _context.ExternalLogins.AnyAsync(l => l.UserId == userId && l.Provider == identity.Provider))
            return new(ExternalOutcomeKind.ProviderAlreadyLinked);
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted);
        if (user == null) return new(ExternalOutcomeKind.AccountUnavailable);

        _context.ExternalLogins.Add(new ExternalLogin { UserId = userId, Provider = identity.Provider, ProviderKey = identity.ProviderKey, Email = identity.Email });
        try { await _context.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            _context.ChangeTracker.Clear(); // A parallel request linked it first.
            return new(ExternalOutcomeKind.LinkedElsewhere);
        }
        return new(ExternalOutcomeKind.Linked, user);
    }

    public async Task<IReadOnlyList<ExternalLinkDto>> ListAsync(int userId) =>
        await _context.ExternalLogins.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.Provider)
            .Select(l => new ExternalLinkDto { Provider = l.Provider, Email = l.Email, LinkedAt = l.LinkedAt }).ToListAsync();

    /// <summary>Disconnects a provider, unless it's the only way left to sign in.</summary>
    public async Task UnlinkAsync(int userId, string provider)
    {
        var user = await _context.Users.Include(u => u.ExternalLogins).FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted)
            ?? throw new KeyNotFoundException("User cannot be found");
        var link = user.ExternalLogins.FirstOrDefault(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"{provider} isn't connected.");
        if (string.IsNullOrEmpty(user.PasswordHash) && user.ExternalLogins.Count == 1)
            throw new InvalidOperationException($"{link.Provider} is your only way to log in. Set a password first: log out and use \"Forgot password?\".");
        _context.ExternalLogins.Remove(link);
        await _context.SaveChangesAsync();
    }
}
