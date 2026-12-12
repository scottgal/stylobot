using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Mostlylucid.BotDetection.UI.Configuration;
using Mostlylucid.BotDetection.UI.Controllers;
using Mostlylucid.BotDetection.UI.Dashboard;
using Mostlylucid.BotDetection.UI.Dashboard.Composition;
using Mostlylucid.BotDetection.UI.Dashboard.Materialization;
using Mostlylucid.BotDetection.UI.Models;
using Mostlylucid.BotDetection.UI.Models.Dashboard.Layout;
using Mostlylucid.BotDetection.UI.Services;
using Xunit;

namespace Mostlylucid.BotDetection.Test.UI;

/// <summary>
///     Period-selector chain lock for the visitors page (rebuild 2026-08-12): the page
///     previously read the traffic envelope at a FIXED 24h window — the scope bar's
///     clicked period never applied. The controller must resolve the baseline-applied
///     ?window= token through the single pinned-window derivation, so the clicked period's
///     bundle is what the page reads.
/// </summary>
public sealed class VisitorsControllerWindowTests
{
    private static VisitorsController NewController(
        Mock<IDashboardContentCache> cache,
        Action<DashboardPageWindow> capture,
        DashboardPageResult? page = null)
    {
        cache.Setup(c => c.GetCurrentAsync(
                It.IsAny<DashboardPageManifest>(), It.IsAny<DashboardPageWindow>(), It.IsAny<CancellationToken>()))
            .Callback<DashboardPageManifest, DashboardPageWindow, CancellationToken>((_, w, _) => capture(w))
            .ReturnsAsync(page ?? DashboardPageResult.Warming);
        return new VisitorsController(
            new Mock<IDashboardEventStore>().Object,
            cache.Object,
            new DefaultDashboardPageManifestSource(),
            Options.Create(new DashboardLayoutOptions { V2Enabled = true, DefaultTimeWindowMinutes = 1440 }))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    [Fact]
    public async Task Index_reads_the_traffic_envelope_at_the_clicked_period()
    {
        // NAMED ARGUMENTS DELIBERATELY (operator directive, 2026-08-21): this exact call
        // used to pass "window" positionally with one extra leading null, silently binding
        // the "7d" token into the `_internal` parameter instead of `window` -- Index.Signature
        // still compiled, the test still ran, and it asserted against the wrong parameter
        // for months (the OTHER two tests in this file had the identical off-by-one and
        // happened to pass anyway, because their expected value coincided with the
        // window=null fallback). Positional args beside a same-typed neighbour are exactly
        // the shape that silently shifts under a signature change and compiles clean either
        // way -- named arguments make the binding explicit and immune to it.
        DashboardPageWindow? captured = null;
        var controller = NewController(new Mock<IDashboardContentCache>(), w => captured = w);

        await controller.Index(
            filter: null, country: null, botType: null, threat: null, fingerprint: null,
            window: "7d", _internal: null, ct: CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Equal(120, captured.BucketMinutes);
        Assert.Equal(7 * 24 * 60, (captured.EndTime!.Value - captured.StartTime!.Value).TotalMinutes);
    }

    [Fact]
    public async Task Index_defaults_to_the_pinned_24h_window()
    {
        DashboardPageWindow? captured = null;
        var controller = NewController(new Mock<IDashboardContentCache>(), w => captured = w);

        await controller.Index(
            filter: null, country: null, botType: null, threat: null, fingerprint: null,
            window: null, _internal: null, ct: CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Equal(20, captured.BucketMinutes);
        Assert.Equal(24 * 60, (captured.EndTime!.Value - captured.StartTime!.Value).TotalMinutes);
    }

    [Fact]
    public async Task Index_ignores_unknown_tokens_and_falls_back_to_24h()
    {
        DashboardPageWindow? captured = null;
        var controller = NewController(new Mock<IDashboardContentCache>(), w => captured = w);

        await controller.Index(
            filter: null, country: null, botType: null, threat: null, fingerprint: null,
            window: "bogus", _internal: null, ct: CancellationToken.None);

        Assert.NotNull(captured);
        Assert.Equal(20, captured.BucketMinutes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Index_waits_for_the_pinned_cache_only_with_push_updates_enabled(bool enablePushUpdates)
    {
        var cache = new Mock<IDashboardContentCache>();
        cache.SetupSequence(c => c.GetCurrentAsync(
                It.IsAny<DashboardPageManifest>(), It.IsAny<DashboardPageWindow>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DashboardPageResult.Warming)
            .ReturnsAsync(new DashboardPageResult(new DashboardDatasetBundle(
                Summary: null, TimeBuckets: null,
                BotAggregate: [new DashboardTopBotEntry { PrimarySignature = "sig", HitCount = 1 }],
                Geo: [], Endpoints: [])));

        var controller = new VisitorsController(
            new Mock<IDashboardEventStore>().Object,
            cache.Object,
            new DefaultDashboardPageManifestSource(),
            Options.Create(new DashboardLayoutOptions { V2Enabled = true, DefaultTimeWindowMinutes = 1440 }),
            dashboardOpts: Options.Create(new StyloBotDashboardOptions { EnablePushUpdates = enablePushUpdates }))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        await controller.Index(
            filter: null, country: null, botType: null, threat: null, fingerprint: null,
            window: "24h", _internal: null, ct: CancellationToken.None);

        cache.Verify(c => c.GetCurrentAsync(
            It.IsAny<DashboardPageManifest>(), It.IsAny<DashboardPageWindow>(), It.IsAny<CancellationToken>()),
            Times.Exactly(enablePushUpdates ? 2 : 1));
        var page = Assert.IsType<DashboardPageResult>(controller.HttpContext.Items["sb.dashboard.pageresult"]);
        Assert.Equal(!enablePushUpdates, page.IsWarming);
    }
}
