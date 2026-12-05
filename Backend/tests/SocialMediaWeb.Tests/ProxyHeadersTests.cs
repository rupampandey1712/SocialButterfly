using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace SocialMediaWeb.Tests;

public sealed class ProxyHeadersTests
{
    [Theory]
    [InlineData("172.30.250.2", true)]
    [InlineData("192.0.2.44", false)]
    [InlineData("127.0.0.1", false)]
    public async Task OnlyTheConfiguredProxy_CanSetClientAddressAndHttpsScheme(string peer, bool trusted)
    {
        await using var parent = new AgentApiTests.AgentHost();
        await using var host = parent.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Security:TrustedProxies:0"] = "172.30.250.2" })));
        var options = host.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>();
        Assert.Equal(IPAddress.Parse("172.30.250.2"), Assert.Single(options.Value.KnownProxies));
        Assert.Empty(options.Value.KnownIPNetworks);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, options);
        await middleware.Invoke(context);
        Assert.Equal(trusted ? "https" : "http", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse(trusted ? "203.0.113.7" : peer), context.Connection.RemoteIpAddress);
    }

    [Theory]
    [InlineData("10.0.1.25", true)]
    [InlineData("10.0.2.1", false)]
    [InlineData("127.0.0.1", false)]
    public async Task ConfiguredNetwork_CanSetClientAddressAndHttpsScheme(string peer, bool trusted)
    {
        await using var parent = new AgentApiTests.AgentHost();
        await using var host = parent.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Security:TrustedNetworks:0"] = "10.0.0.0/23" })));
        var options = host.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>();
        Assert.Empty(options.Value.KnownProxies);
        Assert.Single(options.Value.KnownIPNetworks);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, options).Invoke(context);
        Assert.Equal(trusted ? "https" : "http", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse(trusted ? "203.0.113.7" : peer), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task MismatchedForwardedHeaderChains_AreIgnored()
    {
        await using var parent = new AgentApiTests.AgentHost();
        await using var host = parent.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Security:TrustedProxies:0"] = "172.30.250.2" })));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("172.30.250.2");
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.7, 198.51.100.5";
        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance,
            host.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>()).Invoke(context);
        Assert.Equal("http", context.Request.Scheme);
        Assert.Equal(IPAddress.Parse("172.30.250.2"), context.Connection.RemoteIpAddress);
    }
}
