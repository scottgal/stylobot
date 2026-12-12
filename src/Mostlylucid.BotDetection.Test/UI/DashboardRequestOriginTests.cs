using Microsoft.AspNetCore.Http;
using Mostlylucid.BotDetection.UI.Services.Auth;

namespace Mostlylucid.BotDetection.Test.UI;

public sealed class DashboardRequestOriginTests
{
    [Theory]
    [InlineData("https://dashboard.example", "same-origin", true, true)]
    [InlineData(null, "same-origin", true, true)]
    [InlineData("https://dashboard.example", null, true, true)]
    [InlineData("https://console.example", "same-site", true, false)]
    [InlineData("http://dashboard.example", null, true, false)]
    [InlineData("https://dashboard.example:8443", null, true, false)]
    [InlineData("null", null, true, false)]
    [InlineData(null, null, true, false)]
    [InlineData(null, null, false, true)]
    public void Writes_require_origin_evidence_when_a_cookie_is_present(
        string? origin, string? fetchSite, bool hasCookie, bool allowed)
    {
        var request = new DefaultHttpContext().Request;
        request.Method = HttpMethods.Post;
        request.Scheme = "https";
        request.Host = new HostString("dashboard.example");
        if (origin is not null) request.Headers.Origin = origin;
        if (fetchSite is not null) request.Headers["Sec-Fetch-Site"] = fetchSite;
        if (hasCookie) request.Headers.Cookie = "session=fixture";

        Assert.Equal(allowed, DashboardRequestOrigin.AllowsWrite(request));
    }
}
