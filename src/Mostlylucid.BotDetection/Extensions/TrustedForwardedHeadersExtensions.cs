using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mostlylucid.BotDetection.Middleware;

namespace Mostlylucid.BotDetection.Extensions;

/// <summary>Configures which proxy peers may supply the client address and scheme.</summary>
public static class TrustedForwardedHeadersExtensions
{
    /// <summary>
    /// Reads the proxy allowlist and forward limit from the Network configuration section.
    /// When a local tunnel is enabled, its loopback peer is trusted as well.
    /// </summary>
    public static IServiceCollection AddStyloBotTrustedForwardedHeaders(
        this IServiceCollection services, IConfiguration configuration, bool trustLocalTunnel = false)
    {
        services.AddOptions<ForwardedHeadersOptions>()
            .PostConfigure(options => Configure(options, configuration, trustLocalTunnel))
            .ValidateOnStart();
        return services;
    }

    /// <summary>Retains the socket peer for peer-only trust checks before resolving forwarding.</summary>
    public static IApplicationBuilder UseStyloBotTrustedForwardedHeaders(this IApplicationBuilder app)
    {
        app.Use(static (context, next) =>
        {
            context.Items[BotDetectionMiddleware.OriginalTcpPeerItemKey] = context.Connection.RemoteIpAddress;
            return next(context);
        });
        return app.UseForwardedHeaders();
    }

    /// <summary>Checks the original socket peer against the configured forwarding allowlist.</summary>
    public static bool IsStyloBotTrustedProxy(this HttpContext context, ForwardedHeadersOptions options)
    {
        if (options.ForwardedHeaders == ForwardedHeaders.None ||
            context.Items[BotDetectionMiddleware.OriginalTcpPeerItemKey] is not IPAddress peer)
            return false;

        return options.KnownProxies.Contains(peer) || options.KnownIPNetworks.Any(network => network.Contains(peer))
            || (peer.IsIPv4MappedToIPv6 &&
                (options.KnownProxies.Contains(peer.MapToIPv4()) ||
                 options.KnownIPNetworks.Any(network => network.Contains(peer.MapToIPv4()))));
    }

    internal static void Configure(ForwardedHeadersOptions options, IConfiguration configuration, bool trustLocalTunnel)
    {
        if (configuration.GetValue<bool>("Network:TrustAllForwardedProxies") ||
            configuration.GetValue<bool>("TRUST_ALL_FORWARDED_PROXIES"))
            throw new InvalidOperationException(
                "TrustAllForwardedProxies is no longer supported. Configure Network:KnownProxies or Network:KnownNetworks.");
        if (configuration.GetValue<bool>("ForwardedHeaders_Enabled") ||
            configuration.GetValue<bool>("ASPNETCORE_FORWARDEDHEADERS_ENABLED"))
            throw new InvalidOperationException(
                "Remove ASPNETCORE_FORWARDEDHEADERS_ENABLED. Stylobot must capture the socket peer before forwarding.");

        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var value in ReadList(configuration, "Network:KnownProxies", "KNOWN_PROXIES"))
        {
            if (!IPAddress.TryParse(value, out var address) ||
                address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
                throw new InvalidOperationException($"Invalid forwarded-header proxy IP address '{value}'.");
            options.KnownProxies.Add(address);
        }

        foreach (var value in ReadList(configuration, "Network:KnownNetworks", "KNOWN_NETWORKS"))
        {
            if (!System.Net.IPNetwork.TryParse(value, out var network) || network.PrefixLength == 0)
                throw new InvalidOperationException($"Invalid forwarded-header proxy network '{value}'.");
            options.KnownIPNetworks.Add(network);
        }

        if (trustLocalTunnel)
        {
            options.KnownProxies.Add(IPAddress.Loopback);
            options.KnownProxies.Add(IPAddress.IPv6Loopback);
        }

        var limit = configuration.GetValue("Network:ForwardLimit", 1);
        if (limit < 1)
            throw new InvalidOperationException("Network:ForwardLimit must be at least 1.");
        options.ForwardLimit = limit;
        options.ForwardedHeaders = options.KnownProxies.Count > 0 || options.KnownIPNetworks.Count > 0
            ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
            : ForwardedHeaders.None;

        options.AllowedHosts.Clear();
        foreach (var host in ReadList(configuration, "Network:AllowedForwardedHosts", "ALLOWED_FORWARDED_HOSTS"))
        {
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown)
                throw new InvalidOperationException($"Invalid forwarded host '{host}'. Configure exact hosts without ports.");
            options.AllowedHosts.Add(host);
        }

        if (options.ForwardedHeaders != ForwardedHeaders.None && options.AllowedHosts.Count > 0)
            options.ForwardedHeaders |= ForwardedHeaders.XForwardedHost;
    }

    private static string[] ReadList(IConfiguration config, string key, string alias)
    {
        var values = config[key];
        if (string.IsNullOrWhiteSpace(values)) values = config[alias];
        return (values ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
