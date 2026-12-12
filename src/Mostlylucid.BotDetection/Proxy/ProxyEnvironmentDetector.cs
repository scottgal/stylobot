using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mostlylucid.BotDetection.Middleware;
using Mostlylucid.BotDetection.Models;

namespace Mostlylucid.BotDetection.Proxy;

/// <summary>
/// Detects the proxy topology in front of the application from incoming request headers.
/// Detection runs on the first observed request and is cached for the process lifetime.
/// Config override: BotDetection:ProxyEnvironment:Mode = Cloudflare | CloudFront | Fastly | Nginx | Generic | Direct.
/// </summary>
public sealed class ProxyEnvironmentDetector : IProxyEnvironment
{
    // -1 = not yet detected; >= 0 = (int)ProxyTopology value
    private int _topologyValue = -1;
    private readonly ILogger<ProxyEnvironmentDetector> _logger;
    private readonly ProxyEnvironmentOptions _options;

    public ProxyEnvironmentDetector(
        ILogger<ProxyEnvironmentDetector> logger,
        IOptions<BotDetectionOptions> options)
    {
        _logger = logger;
        _options = options.Value.ProxyEnvironment;

        // Pre-cache when mode is explicitly configured
        if (!_options.IsAutoMode && _options.ParsedMode.HasValue)
        {
            _topologyValue = (int)_options.ParsedMode.Value;
            _logger.LogInformation("Proxy topology configured: {Topology}", _options.ParsedMode.Value);
        }
    }

    /// <inheritdoc/>
    public ProxyTopology DetectedTopology =>
        _topologyValue >= 0 ? (ProxyTopology)_topologyValue : ProxyTopology.Direct;

    /// <inheritdoc/>
    public string GetRealClientIp(HttpContext httpContext)
    {
        EnsureDetected(httpContext);

        return httpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
    }

    /// <inheritdoc/>
    public string GetRealScheme(HttpContext httpContext)
    {
        EnsureDetected(httpContext);
        return httpContext.Request.Scheme;
    }

    // Triggers one-time topology inference from request headers.
    private void EnsureDetected(HttpContext httpContext)
    {
        if (_topologyValue >= 0)
            return;

        if (httpContext.Items[BotDetectionMiddleware.OriginalTcpPeerItemKey] is not System.Net.IPAddress peer
            || peer.Equals(httpContext.Connection.RemoteIpAddress))
            return;

        var detected = InferTopology(httpContext.Request.Headers);

        // Thread-safe one-time write: only the first caller wins
        if (Interlocked.CompareExchange(ref _topologyValue, (int)detected, -1) == -1)
            _logger.LogInformation("Proxy topology auto-detected: {Topology}", detected);
    }

    private static ProxyTopology InferTopology(IHeaderDictionary headers)
    {
        if (headers.ContainsKey("CF-Connecting-IP") || headers.ContainsKey("CF-Ray"))
            return ProxyTopology.Cloudflare;

        if (headers.ContainsKey("CloudFront-Viewer-Address") || headers.ContainsKey("X-Amz-Cf-Id"))
            return ProxyTopology.CloudFront;

        if (headers.ContainsKey("Fastly-Client-IP"))
            return ProxyTopology.Fastly;

        if (headers.ContainsKey("X-Real-IP"))
            return ProxyTopology.Nginx;

        if (headers.ContainsKey("X-Forwarded-For"))
            return ProxyTopology.Generic;

        return ProxyTopology.Direct;
    }
}
