using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Rag;
using Microsoft.EntityFrameworkCore.Storage;

namespace SocialMediaWeb.Tests;

public sealed class RagSqlFactAttribute : FactAttribute
{
    public RagSqlFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RAG_SQL_CONNECTION"))) Skip = "Set RAG_SQL_CONNECTION to verify SQL queries and transactional invalidation.";
    }
}

public sealed class RagSqlIntegrationTests
{
    [RagSqlFact]
    public async Task StoredAccountPasswords_AreSaltedBcryptWithAnAdequateCost()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(Environment.GetEnvironmentVariable("RAG_SQL_CONNECTION")!).Options;
        await using var db = new ApplicationDbContext(options);
        var hashes = await db.Users.Where(user => !user.IsDeleted && user.PasswordHash != null && user.PasswordHash != "").Select(user => user.PasswordHash!).ToArrayAsync();
        Assert.NotEmpty(hashes);
        Assert.True(hashes.All(hash => System.Text.RegularExpressions.Regex.IsMatch(hash, @"^\$2[aby]\$(1[0-9]|2[0-9]|3[01])\$[./A-Za-z0-9]{53}$")),
            "An active account has an unsupported password hash or a bcrypt cost below 10. No stored hash values are logged.");
    }

    [RagSqlFact]
    public async Task SqlVerificationCodes_RejectConcurrentRedemption_AndRollBackFixture()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(Environment.GetEnvironmentVariable("RAG_SQL_CONNECTION")!).Options;
        await using var first = new ApplicationDbContext(options);
        await using var transaction = await first.Database.BeginTransactionAsync();
        var fixture = new VerificationCode { UserId = await first.Users.Select(user => user.Id).FirstAsync(), Target = "synthetic-security-fixture@example.test", Channel = "Email", Purpose = "Login", CodeHash = new string('0', 64), ExpiresAt = DateTime.UtcNow.AddMinutes(1) };
        first.VerificationCodes.Add(fixture); await first.SaveChangesAsync();
        await using var second = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(first.Database.GetDbConnection()).Options);
        await second.Database.UseTransactionAsync(transaction.GetDbTransaction());
        var concurrent = await second.VerificationCodes.SingleAsync(code => code.Id == fixture.Id);
        fixture.ConsumedAt = DateTime.UtcNow; await first.SaveChangesAsync();
        concurrent.ConsumedAt = DateTime.UtcNow;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        await transaction.RollbackAsync();
    }

    [RagSqlFact]
    public async Task SqlCorpus_ResolvesBothScopes_AndRevisionsRollBackWithContent()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(Environment.GetEnvironmentVariable("RAG_SQL_CONNECTION")!).Options;
        await using var db = new ApplicationDbContext(options);
        var corpus = new RagCorpus(db, Options.Create(new RagOptions()));
        var before = await corpus.VersionAsync(default);
        var viewer = await db.Users.Where(user => !user.IsDeleted && (!user.EmailConfirmationRequired || user.EmailConfirmed)).Select(user => user.Id).FirstAsync();
        var authors = await corpus.AuthorsAsync(viewer, "following", default);
        Assert.Contains(viewer, authors!);
        var documents = await corpus.ReadAsync(default);
        var ids = documents.Take(6).Select(document => document.Id).ToArray();
        var resolved = await corpus.ResolveAsync(ids, null, default);
        Assert.Equal(ids.Order(), resolved.Select(document => document.Id).Order());
        Assert.All(await corpus.ResolveAsync(ids, authors, default), document => Assert.Contains(document.PostAuthorId, authors!));

        // No controller, queue or notification calls; all fixture writes are rolled back.
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var fixture = new SocialMediaPost { UserId = viewer, Descriprion = "Synthetic SQL integration fixture.", CreatedAt = DateTime.UtcNow };
            db.Posts.Add(fixture);
            await db.SaveChangesAsync();
            Assert.Equal(before + 1, await corpus.VersionAsync(default));
            Assert.Single(await corpus.ResolveAsync([$"post:{fixture.Id}:0"], null, default));
            db.Posts.Remove(fixture);
            await db.SaveChangesAsync();
            Assert.Equal(before + 2, await corpus.VersionAsync(default));
            Assert.Empty(await corpus.ResolveAsync([$"post:{fixture.Id}:0"], null, default));
            await transaction.RollbackAsync();
        }
        Assert.Equal(before, await corpus.VersionAsync(default));
    }
}
