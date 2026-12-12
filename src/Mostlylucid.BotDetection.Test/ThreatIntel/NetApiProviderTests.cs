using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mostlylucid.BotDetection.Models;
using Mostlylucid.BotDetection.ThreatIntel;
using Mostlylucid.BotDetection.ThreatIntel.Providers;

namespace Mostlylucid.BotDetection.Test.ThreatIntel;

public sealed class NetApiProviderTests
{
    [Fact]
    public async Task Refresh_indexes_exact_ipv4_addresses_and_keeps_the_cache_on_a_malformed_response()
    {
        using var handler = new FeedHandler
        {
            Body = "192.0.2.10\n192.0.2.10\n198.51.100.9\n2001:db8::1\n192.0.2.0/24\n192.2\n"
        };
        using var client = new HttpClient(handler);
        var options = new BotDetectionOptions();
        options.ThreatIntel.Providers.NetApi.Enabled = true;
        var provider = new NetApiProvider(client, Options.Create(options), NullLogger<NetApiProvider>.Instance);
        var listed = new ThreatSubject(ThreatSubjectType.Ip, "192.0.2.10");

        await provider.RefreshAsync(null, CancellationToken.None);

        Assert.Equal(2, provider.GetStatus().CacheSize);
        var verdict = Assert.IsType<ThreatIntelVerdict>(provider.TryLookup(listed));
        Assert.Equal(IntelligenceSignalClass.Reputation, verdict.IntelligenceClass);
        Assert.Null(provider.TryLookup(new ThreatSubject(ThreatSubjectType.Ip, "192.0.2.11")));
        Assert.Null(provider.TryLookup(new ThreatSubject(ThreatSubjectType.Ip, "2001:db8::1")));

        handler.Body = "<html>Upstream error</html>";
        await provider.RefreshAsync(null, CancellationToken.None);

        Assert.True(provider.GetStatus().LastRefreshFailed);
        Assert.NotNull(provider.TryLookup(listed));
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        public string Body { get; set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://netapi.com/api2/netapi-compromised-ips.txt", request.RequestUri?.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) });
        }
    }
}
