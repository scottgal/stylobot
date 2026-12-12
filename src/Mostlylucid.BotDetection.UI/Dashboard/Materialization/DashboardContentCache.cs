using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Mostlylucid.BotDetection.UI.Dashboard.Composition;
using Mostlylucid.Ephemeral;
using Mostlylucid.Ephemeral.Atoms.SlidingCache;

namespace Mostlylucid.BotDetection.UI.Dashboard.Materialization;

/// <summary>
///     Content cache over the canonical <see cref="SlidingCacheAtom{TKey,TValue}"/>.
///     The atom's factory IS the cache-first-read + cold-miss compose in one:
///     <c>GetOrComputeAsync</c> serves the materialized bundle or composes it once.
///     The tick materializer calls <see cref="GetAsync"/> to warm hot pages ahead of
///     reads; the request path calls the same to read. Importance-scored retention
///     keeps the current tick, ages out old snapshots, evicts cold envelopes.
/// </summary>
public sealed class DashboardContentCache : IDashboardContentCache, IAsyncDisposable
{
    private readonly SlidingCacheAtom<DashboardContentKey, DashboardPageResult> _atom;
    private readonly Func<long> _currentTick;
    private readonly IOptions<DashboardMaterializerOptions> _optionsAccessor;
    private readonly SemaphoreSlim? _requestComposeGate;

    // Startup-snapshot only (FOSS hard rule: no runtime options-reload -- hot-reload is
    // commercial-only). Captured once at construction; a config change needs a process restart.
    private DashboardMaterializerOptions _options => _optionsAccessor.Value;

    // Live-envelope registry: the (manifest, window) pairs read recently enough that
    // the materializer should keep warming them. Keyed by envelope so re-reads of the
    // same view refresh the last-seen tick. Age-pruned in LiveEnvelopes().
    private readonly ConcurrentDictionary<DashboardContentEnvelope, LiveEntry> _live = new();

    private sealed record LiveEntry(DashboardPageManifest Manifest, DashboardPageWindow Window, long LastSeenTick);

    // Envelope -> the most recent tick that was warmed (by the materializer or a read).
    // Reads resolve to THIS tick, not strictly the current tick — so a read never cold-
    // misses just because the materializer hasn't composed this exact tick yet; it falls
    // back to the previous warmed tick, which is still in the atom. The tick is the version;
    // the envelope is the key (operator's model). This is what keeps reads reliably warm.
    private readonly ConcurrentDictionary<DashboardContentEnvelope, long> _latestWarmTick = new();

    // Floor-agnostic pointer (2026-08-14, the bucket-drift class): the envelope identity
    // includes the StartBucketTicks/EndBucketTicks floored to the window's BucketMinutes —
    // a read minutes later derives a NEWER floor and never equals the stamped envelope, so
    // the pointer misses and the read serves Warming despite the surviving entry (the
    // 6h/12h-windows-cold class). This registry maps the floor-agnostic identity (every
    // non-floor field) to the LAST-STAMPED full envelope — the read resolves the stamped
    // envelope's floor and hits the surviving entry. Freshness = the last stamp (≤ the
    // wave's cadence).
    private readonly ConcurrentDictionary<FloorAgnosticEnvelopeKey, DashboardPageWindow> _latestWarmWindow = new();

    private sealed record FloorAgnosticEnvelopeKey(
        string PageKey, string WidgetKeysCsv, string AudienceFilter, double? ProbMin,
        string DomainsCsv, int BucketMinutes);

    private static FloorAgnosticEnvelopeKey FloorAgnosticKey(DashboardContentEnvelope env) =>
        new(env.PageKey, env.WidgetKeysCsv, env.AudienceFilter, env.ProbMin, env.DomainsCsv, env.BucketMinutes);

    private void RecordWarm(DashboardContentEnvelope env, long tick, DashboardPageWindow window)
    {
        _latestWarmTick.AddOrUpdate(env, tick, (_, old) => Math.Max(old, tick));
        _latestWarmWindow[FloorAgnosticKey(env)] = window;
    }

    // Resolve the read's window to the LAST-STAMPED window with the same floor-agnostic
    // identity — the read's current-floor window never equals the compose-time stamped
    // one (the atom key's envelope floors the raw times), so the read must hit the
    // stamped window's entry. Bucket drift can never cold-miss again.
    private DashboardPageWindow ResolveStampedWindow(DashboardContentEnvelope readEnv, DashboardPageWindow readWindow) =>
        _latestWarmWindow.TryGetValue(FloorAgnosticKey(readEnv), out var stamped)
            ? stamped
            : readWindow;

    public DashboardContentCache(
        Func<DashboardPageManifest, DashboardPageWindow, CancellationToken, Task<DashboardPageResult>> compose,
        Func<long> currentTick,
        IOptions<DashboardMaterializerOptions> options,
        SignalSink? signals = null)
        : this(compose, currentTick, options, signals, renderOnRequest: false)
    {
    }

    internal DashboardContentCache(
        Func<DashboardPageManifest, DashboardPageWindow, CancellationToken, Task<DashboardPageResult>> compose,
        Func<long> currentTick,
        IOptions<DashboardMaterializerOptions> options,
        SignalSink? signals,
        bool renderOnRequest)
    {
        ArgumentNullException.ThrowIfNull(compose);
        ArgumentNullException.ThrowIfNull(currentTick);
        ArgumentNullException.ThrowIfNull(options);
        _currentTick = currentTick;
        _optionsAccessor = options;
        _requestComposeGate = renderOnRequest ? new SemaphoreSlim(1, 1) : null;

        var sink = signals ?? new SignalSink(
            Math.Max(2, _options.ContentCacheMaxEntries * 2),
            _options.ContentSlidingExpiration);

        _atom = new SlidingCacheAtom<DashboardContentKey, DashboardPageResult>(
            factory: (key, ct) => compose(key.Manifest, key.Window, ct),
            slidingExpiration: _options.ContentSlidingExpiration,
            absoluteExpiration: _options.ContentAbsoluteExpiration,
            maxSize: _options.ContentCacheMaxEntries,
            signals: sink,
            retentionScorer: ScoreRetention);
    }

    public Task<DashboardPageResult> GetAsync(
        DashboardPageManifest manifest, DashboardPageWindow window, long tick, CancellationToken ct)
    {
        var key = new DashboardContentKey(manifest, window, tick);
        // Mark this view live so the materializer keeps it warm at future ticks.
        _live[key.Envelope] = new LiveEntry(manifest, window, _currentTick());

        // STRUCTURAL, not a config valve (§8 Fix 1 of the compose-batch-overload measure-gate
        // incident): the request path NEVER composes on a cold miss, unconditionally. Only
        // WarmAsync -- driven by the tick materializer, off the request thread -- ever calls
        // the atom's factory. A prior ComputeOnColdMiss=false option existed but was a toggle
        // (defaulted true, i.e. off) and had a bug: it recorded ANY read as "warm" even on a
        // miss, clobbering the pointer to an older tick's genuinely-warmed (stale-but-real)
        // snapshot. RecordWarm is now only called on an actual hit.
        if (_atom.TryGet(key, out var existing))
        {
            // P0 (2026-08-13, cold-first-load stuck widgets): a Warming atom (a failed
            // compose's poison-guard result) must NOT advance the latest-warm pointer —
            // stamping it made IsDueForWarm suppress the materializer's retry for the
            // full refresh interval and made GetCurrentAsync resolve the Warming tick
            // instead of the previous REAL snapshot.
            if (!existing!.IsWarming)
                RecordWarm(key.Envelope, tick, key.Window);
            return Task.FromResult(existing!);
        }

        return Task.FromResult(DashboardPageResult.Warming);
    }

    public Task<DashboardPageResult> GetCurrentAsync(
        DashboardPageManifest manifest, DashboardPageWindow window, CancellationToken ct)
    {
        if (_requestComposeGate is not null)
            return ComposeForRequestAsync(new DashboardContentKey(manifest, window, _currentTick()), _requestComposeGate, ct);

        // Resolve to the LATEST warmed tick for this envelope (current or a recent previous),
        // NOT strictly the current tick — so a request while the materializer is behind (slow
        // compose, contention, whatever) still gets the last REAL snapshot instead of a
        // placeholder. Only a truly never-warmed envelope (no entry in _latestWarmTick at all)
        // falls through to a genuine miss at the current tick.
        var env = DashboardContentEnvelope.From(manifest, window);
        // Bucket-drift resolution (2026-08-14): resolve the read's window to the
        // LAST-STAMPED window with the same floor-agnostic identity — the atom key's
        // envelope floors the raw times, so the read must hit the stamped window's entry
        // (the read's current-floor window never equals the compose-time stamped one).
        var stampedWindow = ResolveStampedWindow(env, window);
        var stampedEnv = DashboardContentEnvelope.From(manifest, stampedWindow);
        var readTick = _latestWarmTick.TryGetValue(stampedEnv, out var warmed) ? warmed : _currentTick();
        return GetAsync(manifest, stampedWindow, readTick, ct);
    }

    private async Task<DashboardPageResult> ComposeForRequestAsync(
        DashboardContentKey key, SemaphoreSlim gate, CancellationToken ct)
    {
        if (_atom.TryGet(key, out var cached)) return cached!;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeoutMs = _options.ComposeTimeoutMs > 0
            ? _options.ComposeTimeoutMs
            : DashboardMaterializerOptions.DefaultComposeTimeoutMs;
        budget.CancelAfter(timeoutMs);
        try
        {
            await gate.WaitAsync(budget.Token);
            try
            {
                return await _atom.GetOrComputeAsync(key, budget.Token);
            }
            finally
            {
                gate.Release();
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return DashboardPageResult.Warming;
        }
    }

    public async Task<DashboardPageResult> WarmAsync(
        DashboardPageManifest manifest, DashboardPageWindow window, long tick, CancellationToken ct)
    {
        // Materializer warm: compose (env, tick) and record it as the latest warm — but do
        // NOT touch liveness (the materializer's own warm must not keep an envelope alive).
        var key = new DashboardContentKey(manifest, window, tick);
        var result = await _atom.GetOrComputeAsync(key, ct);
        // P0 (2026-08-13, cold-first-load stuck widgets): stamp the envelope warmed ONLY on
        // a real warm. Previously the tick was recorded BEFORE the compose ran, so a failed
        // compose (poison-guard Warming result) advanced the latest-warm pointer — reads
        // then resolved the Warming tick instead of the previous real snapshot, and
        // IsDueForWarm saw a fresh stamp and suppressed the materializer's retry for the
        // full refresh interval (~60s): shells with no beacon for up to a minute. Failures
        // stay un-stamped, so the next tick retries and reads keep resolving the last REAL
        // snapshot (stale-but-real beats Warming).
        if (!result.IsWarming)
            RecordWarm(key.Envelope, tick, key.Window);
        return result;
    }

    public bool TryGet(
        DashboardPageManifest manifest, DashboardPageWindow window, long tick, out DashboardPageResult? result)
        => _atom.TryGet(new DashboardContentKey(manifest, window, tick), out result);

    public IReadOnlyCollection<(DashboardPageManifest Manifest, DashboardPageWindow Window, int AccessCount, DateTimeOffset LastAccess)> LiveEnvelopes()
    {
        var current = _currentTick();
        var maxAge = _options.LiveEnvelopeMaxAgeTicks;
        var live = new List<(DashboardPageManifest, DashboardPageWindow, int, DateTimeOffset)>();
        foreach (var kvp in _live)
        {
            if (current - kvp.Value.LastSeenTick > maxAge)
            {
                _live.TryRemove(kvp.Key, out _); // aged out — stop warming it
                continue;
            }

            // Hotness is computed AT READ TIME from the atom's own tracking for this envelope's
            // latest known warm tick -- never a value stored alongside _live itself.
            var latestTick = _latestWarmTick.TryGetValue(kvp.Key, out var t) ? t : kvp.Value.LastSeenTick;
            var statsKey = new DashboardContentKey(kvp.Value.Manifest, kvp.Value.Window, latestTick);
            var (accessCount, lastAccess) = _atom.TryGetEntryStats(statsKey, out var stats)
                ? (stats.AccessCount, stats.LastAccess)
                : (0, DateTimeOffset.MinValue);

            live.Add((kvp.Value.Manifest, kvp.Value.Window, accessCount, lastAccess));
        }
        return live;
    }

    /// <summary>
    ///     Importance retention (higher = keep longer): the current tick's bundle is
    ///     what clients are reading (max); recent ticks stay for previous-tick compare;
    ///     older snapshots score near zero and are evicted first under size pressure.
    /// </summary>
    private double ScoreRetention(DashboardContentKey key, DashboardPageResult _)
    {
        var age = _currentTick() - key.Tick;
        if (age <= 0) return 1.0;
        if (age <= _options.RetentionRecentTicks) return 0.5;
        return 0.05;
    }

    public async ValueTask DisposeAsync()
    {
        await _atom.DisposeAsync();
        _requestComposeGate?.Dispose();
    }
}
