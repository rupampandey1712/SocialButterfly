using Microsoft.EntityFrameworkCore;

namespace SocialMediaWeb.Models;

public partial class ApplicationDbContext
{
    public DbSet<RagCorpusState> RagCorpusStates => Set<RagCorpusState>();

    private bool ChangesRagCorpus()
    {
        ChangeTracker.DetectChanges();
        return ChangeTracker.Entries().Any(entry =>
            (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) &&
            (entry.Entity is SocialMediaPost or Comment || entry.Entity is User &&
                (entry.State != EntityState.Modified || entry.Properties.Any(property => property.IsModified &&
                    property.Metadata.Name is nameof(User.Name) or nameof(User.Username) or nameof(User.IsDeleted) or nameof(User.Dob)
                        or nameof(User.EmailConfirmed) or nameof(User.EmailConfirmationRequired)
                        or nameof(User.IsPrivate) or nameof(User.SuspendedAt)))));
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (!ChangesRagCorpus()) return base.SaveChanges(acceptAllChangesOnSuccess);
        if (!Database.IsRelational())
        {
            var state = RagCorpusStates.Find(1);
            if (state == null) { state = new RagCorpusState(); RagCorpusStates.Add(state); }
            state.Version++;
            return Math.Max(0, base.SaveChanges(acceptAllChangesOnSuccess) - 1);
        }
        using var transaction = Database.CurrentTransaction == null ? Database.BeginTransaction() : null;
        var changed = base.SaveChanges(acceptAllChangesOnSuccess);
        Database.ExecuteSqlRaw("UPDATE [RagCorpusStates] SET [Version] = [Version] + 1 WHERE [Id] = 1");
        transaction?.Commit();
        return changed;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (!ChangesRagCorpus()) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (!Database.IsRelational())
        {
            var state = await RagCorpusStates.FindAsync([1], cancellationToken);
            if (state == null) { state = new RagCorpusState(); RagCorpusStates.Add(state); }
            state.Version++;
            return Math.Max(0, await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken) - 1);
        }
        await using var transaction = Database.CurrentTransaction == null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        var changed = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        await Database.ExecuteSqlRawAsync("UPDATE [RagCorpusStates] SET [Version] = [Version] + 1 WHERE [Id] = 1", cancellationToken);
        if (transaction != null) await transaction.CommitAsync(cancellationToken);
        return changed;
    }
}
