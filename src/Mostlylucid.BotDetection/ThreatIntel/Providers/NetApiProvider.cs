using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mostlylucid.BotDetection.Models;

namespace Mostlylucid.BotDetection.ThreatIntel.Providers;

/// <summary>Opt-in IPv4 reputation feed sourced from NetAPI's honeypot observations.</summary>
internal sealed class NetApiProvider(
    HttpClient http,
    IOptions<BotDetectionOptions> options,
    ILogger<NetApiProvider> logger)
    : ThreatIntelOfflineProviderBase(http, logger)
{
    private readonly NetApiOptions _options = options.Value.ThreatIntel.Providers.NetApi;

    public override string Name => "netapi";
    public override TimeSpan RefreshInterval => TimeSpan.FromHours(_options.RefreshHours);
    protected override string Classification => "honeypot-observed";
    protected override IntelligenceSignalClass IntelClass => IntelligenceSignalClass.Reputation;
    protected override double HitConfidence => 0.7;
    protected override bool IsConfiguredEnabled => _options.Enabled;

    protected override async Task<IReadOnlyList<string>> FetchCidrsAsync(HttpClient http, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Url)) return [];
        var body = await http.GetStringAsync(_options.Url, ct);
        var addresses = ParseIpv4Addresses(body);
        if (addresses.Count == 0 && !string.IsNullOrWhiteSpace(body))
            throw new InvalidDataException("The NetAPI feed contained no valid IPv4 addresses.");

        return addresses;
    }

    private static List<string> ParseIpv4Addresses(string body)
    {
        var addresses = new List<string>();
        foreach (var rawLine in body.AsSpan().Split('\n'))
        {
            var line = body.AsSpan()[rawLine].Trim();
            if (!IPAddress.TryParse(line, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                continue;

            var address = ip.ToString();
            if (line.SequenceEqual(address.AsSpan()))
                addresses.Add(address + "/32");
        }

        return addresses;
    }
}

/// <summary>Settings for the opt-in NetAPI reputation feed.</summary>
public sealed class NetApiOptions
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = "https://netapi.com/api2/netapi-compromised-ips.txt";
    public double RefreshHours { get; set; } = 1;
}
