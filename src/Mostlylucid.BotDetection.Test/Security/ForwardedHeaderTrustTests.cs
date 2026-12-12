using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mostlylucid.BotDetection.Extensions;
using Mostlylucid.BotDetection.Helpers;
using Mostlylucid.BotDetection.Models;
using Mostlylucid.BotDetection.Proxy;

namespace Mostlylucid.BotDetection.Test.Security;

public sealed class ForwardedHeaderTrustTests
{
    [Theory]
    [InlineData(null, "192.0.2.20", "http")]
    [InlineData("192.0.2.30", "192.0.2.20", "http")]
    [InlineData("192.0.2.20", "198.51.100.6", "https")]
    public async Task Address_and_scheme_come_from_the_trusted_forwarding_result(
        string? configuredProxy, string expectedAddress, string expectedScheme)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Network:KnownProxies"] = configuredProxy }).Build();
        var forwarded = new ForwardedHeadersOptions();
        TrustedForwardedHeadersExtensions.Configure(forwarded, configuration, trustLocalTunnel: false);

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.20");
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.6";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask,
            NullLoggerFactory.Instance, Options.Create(forwarded));
        await middleware.Invoke(context);

        var detector = new ProxyEnvironmentDetector(NullLogger<ProxyEnvironmentDetector>.Instance,
            Options.Create(new BotDetectionOptions()));
        Assert.Equal(expectedAddress, ClientIpResolver.Resolve(context));
        Assert.Equal(expectedAddress, detector.GetRealClientIp(context));
        Assert.Equal(expectedScheme, detector.GetRealScheme(context));
    }

    [Theory]
    [InlineData("www.stylo.bot", "www.stylo.bot")]
    [InlineData("unlisted.example", "origin.internal")]
    public async Task Trusted_proxy_can_only_forward_allowlisted_hosts(string forwardedHost, string expectedHost)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Network:KnownProxies"] = "192.0.2.20",
            ["Network:AllowedForwardedHosts"] = "stylo.bot;www.stylo.bot"
        }).Build();
        var forwarded = new ForwardedHeadersOptions();
        TrustedForwardedHeadersExtensions.Configure(forwarded, configuration, trustLocalTunnel: false);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.20");
        context.Request.Host = new HostString("origin.internal");
        context.Request.Headers["X-Forwarded-Host"] = forwardedHost;
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask,
            NullLoggerFactory.Instance, Options.Create(forwarded));

        await middleware.Invoke(context);

        Assert.Equal(expectedHost, context.Request.Host.Host);
    }

    [Theory]
    [InlineData("Network:TrustAllForwardedProxies", "true")]
    [InlineData("Network:KnownNetworks", "0.0.0.0/0")]
    [InlineData("Network:KnownProxies", "wrong-value")]
    [InlineData("Network:AllowedForwardedHosts", "*.stylo.bot")]
    public void Invalid_or_unrestricted_proxy_configuration_is_rejected(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [key] = value }).Build();
        Assert.Throws<InvalidOperationException>(() => TrustedForwardedHeadersExtensions.Configure(
            new ForwardedHeadersOptions(), configuration, trustLocalTunnel: false));
    }
}
