using Microsoft.AspNetCore.Http;
using Mostlylucid.BotDetection.Proxy;

namespace Mostlylucid.BotDetection.Helpers;

/// <summary>
///     Shared client-IP resolution, extracted from <see cref="Orchestration.Atoms.IpAtom"/>
///     so other atoms (e.g. <see cref="Orchestration.Atoms.WebhookSensor"/>) resolve the same
///     CLIENT ip -- never the raw TCP peer alone -- without duplicating the fallback chain.
/// </summary>
/// <remarks>
///     Uses the connection address as resolved by the host's trusted-proxy middleware.
///     Hosts may supply their own trusted <see cref="IProxyEnvironment"/> implementation.
/// </remarks>
public static class ClientIpResolver
{
    public static string Resolve(HttpContext context, IProxyEnvironment? proxyEnvironment = null)
    {
        if (proxyEnvironment is not null)
            return proxyEnvironment.GetRealClientIp(context);

        return context.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
    }
}
