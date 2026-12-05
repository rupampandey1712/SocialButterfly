using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SocialMediaWeb.Models;
using SocialMediaWeb.Security;

namespace SocialMediaWeb.Tests;

public sealed class SecurityAuditTests
{
    [Theory]
    [InlineData("post-images")]
    [InlineData("stories")]
    [InlineData("profile-images")]
    public async Task PublicUploads_RejectSpoofedImageBeforeContactingStorage(string container)
    {
        var service = new SocialMediaWeb.Services.Classes.BlobStorageService(new Azure.Storage.Blobs.BlobServiceClient("UseDevelopmentStorage=true"),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SocialMediaWeb.Services.Classes.BlobStorageService>.Instance,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await using var content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("<html><script>alert('x')</script></html>"));
        var file = new Microsoft.AspNetCore.Http.FormFile(content, 0, content.Length, "file", "photo.png") { Headers = new Microsoft.AspNetCore.Http.HeaderDictionary(), ContentType = "image/png" };
        await Assert.ThrowsAsync<ArgumentException>(() => service.UploadAsync(file, container));
    }

    [Theory]
    [InlineData("/tables")]
    [InlineData("/maps")]
    [InlineData("/calendar")]
    public async Task DirectAdminPageUrls_RequireCurrentAdminAccess(string path)
    {
        await using var host = new AgentApiTests.AgentHost();
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var anonymous = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode); Assert.Equal("/login", anonymous.Headers.Location!.ToString());
        client.DefaultRequestHeaders.Authorization = new("Bearer", AgentApiTests.AgentHost.Token("Admin"));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task ForgedBearerHeader_CannotReuseCookieToBypassCsrf()
    {
        await using var host = new AgentApiTests.AgentHost();
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{AuthCookies.SessionCookie}={AgentApiTests.AgentHost.Token()}");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/GenAi/generate-text", new { prompt = "Hello" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "forged-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/GenAi/generate-text", new { prompt = "Hello" })).StatusCode);
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/GenAi/generate-text", new { prompt = "Hello" })).StatusCode);
    }

    [Fact]
    public async Task AdminApi_UsesCurrentDatabaseRole_EvenForAnAdminJwt()
    {
        await using var host = new AgentApiTests.AgentHost();
        using var client = host.AuthenticatedClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", AgentApiTests.AgentHost.Token("Admin"));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/Admin/GetUserDetail")).StatusCode);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.Single().Role = "Admin"; await db.SaveChangesAsync();
        }
        // An administrator without two-factor authentication acts as a regular member.
        var pending = await client.GetAsync("/api/Admin/GetUserDetail");
        Assert.Equal(HttpStatusCode.Forbidden, pending.StatusCode);
        Assert.Contains("admin_mfa_required", await pending.Content.ReadAsStringAsync());
        var session = await client.GetStringAsync("/api/Account/session");
        Assert.Contains("\"adminMfaRequired\":true", session);
        Assert.Contains("\"role\":\"Admin\"", session);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.Single().MfaEnabled = true; await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/Admin/GetUserDetail")).StatusCode);
        Assert.Contains("\"adminMfaRequired\":false", await client.GetStringAsync("/api/Account/session"));
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.Single().Role = "User"; await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/Admin/GetUserDetail")).StatusCode);
    }

    [Fact]
    public async Task PasswordChange_RevokesOldJwt_AndNewVersionAuthenticates()
    {
        await using var host = new AgentApiTests.AgentHost();
        using var client = host.AuthenticatedClient();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            SocialMediaWeb.Services.Classes.UserService.SetPassword(db.Users.Single(), "A new secret password");
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/GenAi/workflows")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", AgentApiTests.AgentHost.Token(version: 1));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/GenAi/workflows")).StatusCode);
    }

    [Fact]
    public void Passwords_HaveUniqueSaltAndExplicitCost_AndNeverSerialize()
    {
        const string password = "A long secret password";
        var one = PasswordSecurity.Hash(password); var two = PasswordSecurity.Hash(password);
        Assert.NotEqual(one, two); Assert.Equal("12", one.Split('$')[2]);
        Assert.True(PasswordSecurity.Verify(password, one)); Assert.False(PasswordSecurity.Verify("wrong", one));
        Assert.False(PasswordSecurity.Verify(password, "not-a-hash"));
        Assert.True(PasswordSecurity.NeedsUpgrade(BCrypt.Net.BCrypt.HashPassword(password, BCrypt.Net.BCrypt.GenerateSalt(10))));
        var json = JsonSerializer.Serialize(new User { PasswordHash = one, SessionVersion = 3 });
        Assert.DoesNotContain("PasswordHash", json); Assert.DoesNotContain(one, json); Assert.DoesNotContain("SessionVersion", json);
    }

    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("12345678\0tail")]
    [InlineData("😀😀😀😀😀😀😀😀😀😀😀😀😀😀😀😀😀😀😀")]
    public void NewPasswords_DoNotSilentlyTruncate(string password) => Assert.Throws<ArgumentException>(() => PasswordSecurity.Hash(password));

    [Fact]
    public async Task PrivateMediaContainer_IsNotReachableThroughPublicMediaProxy()
    {
        await using var host = new AgentApiTests.AgentHost();
        using var client = host.AuthenticatedClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/PublicMedia/private-attachments/secret.png")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/PublicMedia/post-images/attack.html")).StatusCode);
    }
}
