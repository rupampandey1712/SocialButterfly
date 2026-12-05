using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Models;
using SocialMediaWeb.Services.Classes;
using SocialMediaWeb.Services.Interfaces;

namespace SocialMediaWeb.Tests;

public class UserServiceTests
{
    [Fact]
    public async Task RegisterAsync_WithNewUser_HashesPasswordAndDefaultsRole()
    {
        await using var context = TestDbContextFactory.Create();
        var service = CreateService(context);

        await service.RegisterAsync(new UserRegistrationDto
        { AcceptTerms = true, AcknowledgePrivacy = true, PolicyVersion = SocialMediaWeb.Security.PrivacyRules.PolicyVersion, Dob = new DateTime(2000, 1, 1), 
            Name = "New User",
            Email = "new@test.com",
            Password = "Password123"
        });

        var user = Assert.Single(context.Users);
        Assert.Equal("User", user.Role);
        Assert.NotEqual("Password123", user.PasswordHash);
        Assert.True(BCrypt.Net.BCrypt.Verify("Password123", user.PasswordHash));
    }

    [Fact]
    public async Task RegisterAsync_WithExistingEmail_ThrowsInvalidOperationException()
    {
        await using var context = TestDbContextFactory.Create();
        context.Users.Add(new User { Email = "exists@test.com", PasswordHash = "hash" });
        await context.SaveChangesAsync();
        var service = CreateService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegisterAsync(new UserRegistrationDto
            { AcceptTerms = true, AcknowledgePrivacy = true, PolicyVersion = SocialMediaWeb.Security.PrivacyRules.PolicyVersion, Dob = new DateTime(2000, 1, 1), 
                Email = "exists@test.com",
                Password = "Password123"
            }));
    }

    [Fact]
    public async Task LoginAsync_WithValidCredentials_ReturnsJwtToken()
    {
        await using var context = TestDbContextFactory.Create();
        context.Users.Add(new User
        {
            Id = 1,
            Email = "login@test.com",
            Role = "User",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Password123")
        });
        await context.SaveChangesAsync();
        var service = CreateService(context);

        var result = await service.LoginAsync(new UserLoginDto
        {
            Email = "login@test.com",
            Password = "Password123"
        });

        Assert.Equal(1, result.Id);
        Assert.False(string.IsNullOrWhiteSpace(result.Token));
    }

    private static UserService CreateService(ApplicationDbContext context)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWT:Secret"] = "this-is-a-test-secret-with-enough-length",
                ["JWT:ValidIssuer"] = "test-issuer",
                ["JWT:ValidAudience"] = "test-audience",
                ["JWT:TokenValidityInMinutes"] = "60"
            })
            .Build();

        return new UserService(
            context,
            configuration,
            new FakeBlobStorageService(),
            new HttpContextAccessor());
    }

    /// <summary>
    /// In-memory fake for IBlobStorageService used in unit tests.
    /// Returns deterministic URLs without requiring Azure Storage or Azurite.
    /// </summary>
    private sealed class FakeBlobStorageService : IBlobStorageService
    {
        public Task<string> UploadAsync(IFormFile file, string containerName)
        {
            var blobName = $"{Path.GetFileNameWithoutExtension(file.FileName)}_{DateTime.UtcNow.Ticks}{Path.GetExtension(file.FileName)}";
            return Task.FromResult($"http://localhost:10000/devstoreaccount1/{containerName}/{blobName}");
        }

        public Task DeleteAsync(string blobUrl, string containerName)
        {
            return Task.CompletedTask;
        }

        public string GetBlobUrl(string containerName, string blobName)
        {
            return $"http://localhost:10000/devstoreaccount1/{containerName}/{blobName}";
        }

        public string? ToPublicUrl(string? blobUrl)
        {
            return blobUrl;
        }
    }
}
