using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mostlylucid.BotDetection.Middleware;
using Mostlylucid.BotDetection.Models;
using Mostlylucid.BotDetection.Proxy;

namespace Mostlylucid.BotDetection.Orchestration.Tests.Unit;

/// <summary>
///     Unit tests for ProxyEnvironmentDetector.
///     Covers topology inference after trusted forwarding, canonical connection values,
///     configuration overrides, and thread-safe one-time caching.
/// </summary>
public class ProxyEnvironmentDetectorTests
{
    // ==========================================
    // Helpers
    // ==========================================

    private static ProxyEnvironmentDetector CreateDetector(string mode = "Auto")
    {
        var options = new BotDetectionOptions
        {
            ProxyEnvironment = new ProxyEnvironmentOptions { Mode = mode }
        };
        return new ProxyEnvironmentDetector(
            NullLogger<ProxyEnvironmentDetector>.Instance,
            Options.Create(options));
    }

    private static DefaultHttpContext CreateContext(
        Dictionary<string, string>? headers = null,
        string? remoteIp = null)
    {
        var ctx = new DefaultHttpContext();
        if (headers != null)
            foreach (var (k, v) in headers)
                ctx.Request.Headers[k] = v;
        if (remoteIp != null && IPAddress.TryParse(remoteIp, out var ip))
            ctx.Connection.RemoteIpAddress = ip;
        return ctx;
    }

    private static DefaultHttpContext CreateForwardedContext(Dictionary<string, string> headers)
    {
        var context = CreateContext(headers, remoteIp: "198.51.100.10");
        context.Items[BotDetectionMiddleware.OriginalTcpPeerItemKey] = IPAddress.Parse("192.0.2.10");
        return context;
    }

    // ==========================================
    // Topology detection - auto mode
    // ==========================================

    [Fact]
    public void DetectedTopology_NoHeaders_ReturnsDirect()
    {
        var detector = CreateDetector();
        var ctx = CreateContext();

        _ = detector.GetRealClientIp(ctx); // triggers detection

        Assert.Equal(ProxyTopology.Direct, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_CfConnectingIpHeader_ReturnsCloudflare()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["CF-Connecting-IP"] = "1.2.3.4" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Cloudflare, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_CfRayHeader_ReturnsCloudflare()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["CF-Ray"] = "abc123-LHR" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Cloudflare, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_CloudFrontViewerAddressHeader_ReturnsCloudFront()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["CloudFront-Viewer-Address"] = "1.2.3.4:54321" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.CloudFront, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_XAmzCfIdHeader_ReturnsCloudFront()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["X-Amz-Cf-Id"] = "somevalue" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.CloudFront, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_FastlyClientIpHeader_ReturnsFastly()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["Fastly-Client-IP"] = "5.6.7.8" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Fastly, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_XRealIpHeader_ReturnsNginx()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["X-Real-IP"] = "9.10.11.12" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Nginx, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_XForwardedForOnly_ReturnsGeneric()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["X-Forwarded-For"] = "20.30.40.50" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Generic, detector.DetectedTopology);
    }

    // ==========================================
    // Config override - mode takes precedence
    // ==========================================

    [Fact]
    public void DetectedTopology_ModeCloudflare_IgnoresHeaders()
    {
        var detector = CreateDetector(mode: "Cloudflare");

        // Even with no CF headers, should be Cloudflare from config
        var ctx = CreateContext();
        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Cloudflare, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_ModeDirect_IgnoresXForwardedForHeader()
    {
        var detector = CreateDetector(mode: "Direct");
        var ctx = CreateContext(new Dictionary<string, string> { ["X-Forwarded-For"] = "1.2.3.4" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Direct, detector.DetectedTopology);
    }

    [Theory]
    [InlineData("cloudflare", ProxyTopology.Cloudflare)]
    [InlineData("CLOUDFLARE", ProxyTopology.Cloudflare)]
    [InlineData("CloudFront", ProxyTopology.CloudFront)]
    [InlineData("fastly", ProxyTopology.Fastly)]
    [InlineData("nginx", ProxyTopology.Nginx)]
    [InlineData("generic", ProxyTopology.Generic)]
    [InlineData("direct", ProxyTopology.Direct)]
    public void DetectedTopology_ModeIsCaseInsensitive(string mode, ProxyTopology expected)
    {
        var detector = CreateDetector(mode: mode);
        _ = detector.GetRealClientIp(CreateContext());
        Assert.Equal(expected, detector.DetectedTopology);
    }

    [Theory]
    [InlineData("Auto")]
    [InlineData("auto")]
    [InlineData("")]
    public void DetectedTopology_AutoMode_PerformsAutoDetection(string mode)
    {
        var detector = CreateDetector(mode: mode);
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["CF-Connecting-IP"] = "1.2.3.4" });

        _ = detector.GetRealClientIp(ctx);

        Assert.Equal(ProxyTopology.Cloudflare, detector.DetectedTopology);
    }

    [Theory]
    [InlineData("Cloudflare", "CF-Connecting-IP", "203.0.113.22")]
    [InlineData("CloudFront", "CloudFront-Viewer-Address", "203.0.113.22:54321")]
    [InlineData("Fastly", "Fastly-Client-IP", "203.0.113.22")]
    [InlineData("Nginx", "X-Real-IP", "203.0.113.22")]
    [InlineData("Generic", "X-Forwarded-For", "203.0.113.22, 192.0.2.10")]
    public void GetRealClientIp_UsesTheCanonicalConnectionAddress(string mode, string headerName, string headerValue)
    {
        var detector = CreateDetector(mode);
        var ctx = CreateForwardedContext(new Dictionary<string, string> { [headerName] = headerValue });

        Assert.Equal("198.51.100.10", detector.GetRealClientIp(ctx));
    }

    [Fact]
    public void GetRealClientIp_NoConnectionAddress_ReturnsEmpty()
    {
        var detector = CreateDetector(mode: "Generic");
        var ctx = CreateContext(new Dictionary<string, string> { ["X-Forwarded-For"] = "203.0.113.22" });

        Assert.Equal(string.Empty, detector.GetRealClientIp(ctx));
    }

    [Theory]
    [InlineData("Cloudflare", "http", "https")]
    [InlineData("Nginx", "https", "http")]
    [InlineData("Generic", "http", "HTTPS, http")]
    public void GetRealScheme_UsesTheCanonicalRequestScheme(string mode, string scheme, string headerValue)
    {
        var detector = CreateDetector(mode);
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["X-Forwarded-Proto"] = headerValue });
        ctx.Request.Scheme = scheme;

        Assert.Equal(scheme, detector.GetRealScheme(ctx));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetectedTopology_RequiresTrustedForwardingBeforeCaching(bool recordOriginalPeer)
    {
        var detector = CreateDetector();
        var direct = CreateContext(new Dictionary<string, string> { ["CF-Ray"] = "untrusted" },
            remoteIp: "192.0.2.10");
        if (recordOriginalPeer)
            direct.Items[BotDetectionMiddleware.OriginalTcpPeerItemKey] = direct.Connection.RemoteIpAddress;

        Assert.Equal("192.0.2.10", detector.GetRealClientIp(direct));
        Assert.Equal(ProxyTopology.Direct, detector.DetectedTopology);

        var forwarded = CreateForwardedContext(new Dictionary<string, string> { ["Fastly-Client-IP"] = "198.51.100.10" });
        Assert.Equal("198.51.100.10", detector.GetRealClientIp(forwarded));
        Assert.Equal(ProxyTopology.Fastly, detector.DetectedTopology);
    }

    // ==========================================
    // One-time caching behaviour
    // ==========================================

    [Fact]
    public void DetectedTopology_CachedAfterFirstRequest_NotRedetectedOnSecondRequest()
    {
        var detector = CreateDetector();

        // First request - Cloudflare
        var ctx1 = CreateForwardedContext(new Dictionary<string, string> { ["CF-Connecting-IP"] = "1.1.1.1" });
        _ = detector.GetRealClientIp(ctx1);
        Assert.Equal(ProxyTopology.Cloudflare, detector.DetectedTopology);

        // Second request - no CF headers (simulates a different client hitting the same instance)
        var ctx2 = CreateForwardedContext(new Dictionary<string, string> { ["X-Forwarded-For"] = "2.2.2.2" });
        _ = detector.GetRealClientIp(ctx2);

        // Topology should NOT change - it was cached from first request
        Assert.Equal(ProxyTopology.Cloudflare, detector.DetectedTopology);
    }

    [Fact]
    public void DetectedTopology_InitialValueBeforeFirstRequest_IsDirect()
    {
        var detector = CreateDetector();
        // No request has been seen yet
        Assert.Equal(ProxyTopology.Direct, detector.DetectedTopology);
    }

    // ==========================================
    // Thread safety
    // ==========================================

    [Fact]
    public async Task DetectedTopology_ConcurrentFirstRequests_TopologySetExactlyOnce()
    {
        var detector = CreateDetector();
        var ctx = CreateForwardedContext(new Dictionary<string, string> { ["CF-Connecting-IP"] = "1.1.1.1" });

        // Simulate many concurrent first requests
        var tasks = Enumerable.Range(0, 50)
            .Select(_ => Task.Run(() => detector.GetRealClientIp(ctx)))
            .ToArray();

        await Task.WhenAll(tasks);

        // Topology must be Cloudflare regardless of which thread won
        Assert.Equal(ProxyTopology.Cloudflare, detector.DetectedTopology);
    }
}
