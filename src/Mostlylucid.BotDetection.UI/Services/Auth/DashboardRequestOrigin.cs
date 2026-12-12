using Microsoft.AspNetCore.Http;

namespace Mostlylucid.BotDetection.UI.Services.Auth;

/// <summary>Checks browser request origin before processing dashboard writes.</summary>
public static class DashboardRequestOrigin
{
    public static bool AllowsWrite(HttpRequest request)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) ||
            HttpMethods.IsOptions(request.Method))
            return true;

        var fetchSite = request.Headers["Sec-Fetch-Site"];
        if (fetchSite.Count > 0 && (fetchSite.Count != 1 || fetchSite[0] != "same-origin"))
            return false;

        var origin = request.Headers.Origin;
        if (origin.Count == 0)
            return fetchSite.Count == 1 || request.Headers.Cookie.Count == 0;

        return origin.Count == 1 &&
               Uri.TryCreate(origin[0], UriKind.Absolute, out var caller) &&
               Uri.TryCreate($"{request.Scheme}://{request.Host.ToUriComponent()}", UriKind.Absolute, out var dashboard) &&
               caller.Scheme == dashboard.Scheme && caller.Host == dashboard.Host && caller.Port == dashboard.Port &&
               caller.UserInfo.Length == 0 && caller.PathAndQuery == "/" && caller.Fragment.Length == 0;
    }
}
