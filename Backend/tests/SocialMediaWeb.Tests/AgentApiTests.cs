using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using SocialMediaWeb.Models;
using Microsoft.IdentityModel.Tokens;
using SocialMediaWeb.Dtos;
using SocialMediaWeb.Security;
using SocialMediaWeb.Services.Agents;

namespace SocialMediaWeb.Tests;

public class AgentApiTests
{
    [Fact]
    public async Task PendingEmailAccount_CannotUseAnExistingJwtUntilConfirmed()
    {
        await using var host = new AgentHost();
        using var client = host.AuthenticatedClient();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = db.Users.Single();
            user.EmailConfirmationRequired = true;
            user.EmailConfirmed = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/GenAi/workflows")).StatusCode);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.Single().EmailConfirmed = true;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/GenAi/workflows")).StatusCode);
    }

    [Fact]
    public async Task ExistingGenerateTextContract_IsPreserved()
    {
        await using var host = new AgentHost();
        using var client = host.AuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/GenAi/generate-text", new { prompt = "Hello" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("TextAssistant output", (await response.Content.ReadFromJsonAsync<GenAiGenerateTextResponseDto>())!.Text);
    }

    [Fact]
    public async Task Authentication_AndCookieCsrf_AreRequired()
    {
        await using var host = new AgentHost();
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/GenAi/workflows")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "invalid");
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        client.DefaultRequestHeaders.Add("Cookie", $"{AuthCookies.SessionCookie}={AgentHost.Token()}");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden" })).StatusCode);
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", $"{AuthCookies.SessionCookie}={AgentHost.Token()}; XSRF-TOKEN=test-xsrf");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", "test-xsrf");
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden" })).StatusCode);
    }

    [Fact]
    public async Task ValidationAndSharedRateLimit_RunThroughMiddleware()
    {
        await using var host = new AgentHost();
        using var client = host.AuthenticatedClient();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden", workflow = "repurpose-post" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/GenAi/generate-text", new { prompt = " " })).StatusCode);
        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.OK,
                (await client.PostAsJsonAsync("/api/GenAi/generate-text", new { prompt = "Hello" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden" })).StatusCode);
    }

    [Fact]
    public async Task MissingCredentials_ReturnUnavailable_WithoutBreakingStatus()
    {
        await using var host = new AgentHost(apiKey: "");
        using var client = host.AuthenticatedClient();
        Assert.False((await client.GetFromJsonAsync<AgentWorkflowStatusDto>("/api/GenAi/workflows"))!.Configured);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden" })).StatusCode);
    }

    internal sealed class AgentHost(string? simulationUrl = null, string model = "success", string apiKey = "simulation-only", int timeoutSeconds = 5)
        : WebApplicationFactory<Program>
    {
        private const string Key = "test-only-agent-api-signing-key-at-least-32-characters";
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JWT:Secret"] = Key, ["JWT:ValidIssuer"] = "agent-tests", ["JWT:ValidAudience"] = "agent-tests",
                ["Admin:Email"] = "", ["Database:ApplyMigrations"] = "false",
                ["GenAI:BaseUrl"] = simulationUrl ?? "http://127.0.0.1:1/v1",
                ["GenAI:ApiKey"] = apiKey, ["GenAI:Model"] = model,
                ["GenAI:TimeoutSeconds"] = timeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)
            }));
            builder.ConfigureServices(services =>
            {
                // Authentication now checks the account as well as the JWT signature.
                var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
                using (var seed = new ApplicationDbContext(options))
                {
                    seed.Users.Add(new User { Id = 123, Email = "agent@test.com", EmailConfirmed = true });
                    seed.SaveChanges();
                }
                services.RemoveAll<ApplicationDbContext>();
                services.AddScoped(_ => new ApplicationDbContext(options));
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
            });
            if (simulationUrl is null)
                builder.ConfigureServices(services => services.AddSingleton<IContentAgentFactory>(
                    new AgentWorkflowTests.ScriptedFactory((name, _, _) => Task.FromResult($"{name} output"))));
        }

        public HttpClient AuthenticatedClient()
        {
            var client = CreateClient(new() { BaseAddress = new Uri("https://localhost") });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token());
            return client;
        }

        public static string Token(string role = "User", int version = 0) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            "agent-tests", "agent-tests", [new Claim(ClaimTypes.NameIdentifier, "123"), new Claim(ClaimTypes.Role, role), new Claim("session_version", version.ToString())],
            expires: DateTime.UtcNow.AddMinutes(10), signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)), SecurityAlgorithms.HmacSha256)));
    }
}

// Opt in to real SDK + HTTP tests by starting the checked-in Postman simulation.
public sealed class SimulationFactAttribute : FactAttribute
{
    public SimulationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GENAI_SIMULATION_URL")))
            Skip = "Start postman/simulations/agents.sim.yaml and set GENAI_SIMULATION_URL.";
    }
}

public class AgentSimulationTests
{
    [SimulationFact]
    public async Task RealSdk_CompletesBothWorkflows_AndLegacyEndpoint()
    {
        await using var host = Host("success");
        using var client = host.AuthenticatedClient();
        foreach (var workflow in new[] { "create-post", "repurpose-post" })
        {
            var response = await client.PostAsJsonAsync("/api/GenAi/workflows", new
            { brief = "Garden opening", workflow, sourceText = "The garden opens Sunday.", tone = "friendly" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<AgentWorkflowResponseDto>();
            Assert.Equal("The garden opens Sunday. Join us!", result!.Text);
            Assert.Equal(new[] { "Planner", "Writer", "Reviewer", "Editor" }, result.Steps.Select(s => s.Agent));
            Assert.True(result.RequiresReview);
        }
        var legacy = await client.PostAsJsonAsync("/api/GenAi/generate-text", new { prompt = "Hello" });
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        Assert.Equal("Hello from the model.", (await legacy.Content.ReadFromJsonAsync<GenAiGenerateTextResponseDto>())!.Text);
    }

    [SimulationFact]
    public async Task RealSdk_FailuresReturnSafeErrors()
    {
        foreach (var model in new[] { "error-401", "error-429", "error-503", "malformed", "empty", "oversized", "review-failure", "truncated", "filtered" })
        {
            await using var host = Host(model);
            using var client = host.AuthenticatedClient();
            var response = await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden opening" });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("upstream-secret", body);
            Assert.DoesNotContain("simulation-only", body);
        }
    }

    [SimulationFact]
    public async Task RealSdk_DeadlineReturnsGatewayTimeout()
    {
        await using var host = Host("slow");
        using var client = host.AuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/GenAi/workflows", new { brief = "Garden opening" });
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    private static AgentApiTests.AgentHost Host(string model) => new(
        Environment.GetEnvironmentVariable("GENAI_SIMULATION_URL")!, model);
}
