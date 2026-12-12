using Mostlylucid.BotDetection.Services;

namespace Mostlylucid.BotDetection.UI.Services;

/// <summary>
///     Bot-name resolution for session list rows. PersistedSession.BotName is written at
///     session-end and is usually null because the signature description pipeline names the
///     bot (e.g. "GPTBot", "wget") AFTER the session row was persisted. Two fallbacks:
///     <list type="number">
///         <item>SignatureAggregateCache.TryGet — in-memory, fast, but empty across container restart.</item>
///         <item>IDashboardEventStore.GetSignaturesAsync — persistent, survives restart.</item>
///     </list>
///     Sessions widget renders SbSessionsList from three code paths
///     (SbSessionsListViewComponent, SbWidgetBatchMiddleware, StyloBotDashboardMiddleware);
///     all three use the same helpers here.
/// </summary>
public static class SessionEnrichmentExtensions
{
    /// <summary>
    ///     Fetch the most recent signatures and build a primarySignature -> botName lookup.
    ///     One DB call per render — callers cache the result for the duration of the request.
    /// </summary>
    public static async Task<Dictionary<string, string?>> LoadSignatureLookupAsync(
        this IDashboardEventStore store,
        int limit = 500)
    {
        var lookup = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            var recent = await store.GetSignaturesAsync(limit);
            foreach (var s in recent)
                lookup[s.PrimarySignature] = s.BotName;
        }
        catch
        {
            // store unavailable -- caller falls through to cache-only resolution
        }
        return lookup;
    }

    /// <summary>
    ///     Resolve a signature's display name from the canonical read-through path.
    ///     The LFU <see cref="SignatureAggregateCache"/> is the source of truth at
    ///     read time -- it gets the latest composed name from the matcher's
    ///     <c>EmitDisplayNameSignal</c> recompose, so the dashboard list, the
    ///     signature-detail page, and the "Your Detection" card all see the same
    ///     name on the same render.
    ///
    ///     Prefer the current name in the write-through cache or persisted signature.
    ///     Historical request names and raw request evidence cover signatures with
    ///     no resolved name yet.
    /// </summary>
    public static string? ResolveBotName(
        this Dictionary<string, string?> signatureLookup,
        SignatureAggregateCache? cache,
        string signature,
        string? storedName,
        string? botType = null,
        string? countryCode = null,
        string? userAgent = null,
        double? botProbability = null)
    {
        var cached = cache?.GetResolvedName(signature);
        signatureLookup.TryGetValue(signature, out var canonicalName);
        // The write-through cache and the signature record hold the current name.
        // The per-request row is the fallback for historical signatures with no record.
        var resolved = !FingerprintNameComposer.IsFallback(cached)
            ? cached
            : !FingerprintNameComposer.IsFallback(canonicalName)
                ? canonicalName
                : storedName;
        return ProvisionalNameProjection.Resolve(resolved, signature, botType, countryCode, userAgent, botProbability);
    }

    /// <summary>
    ///     Fetch the most-recent top-N signatures (24h window) and build a
    ///     primarySignature -> raw User-Agent lookup. Sources from
    ///     <c>GetTopBotsAsync</c> because <c>GetSignaturesAsync</c>'s
    ///     <see cref="DashboardSignatureEvent"/> projection doesn't carry UA --
    ///     the signatures table schema has no <c>user_agent_raw</c> column;
    ///     detections does, and TopBotsAsync's per-signature aggregation
    ///     already surfaces the latest UA per row after the identity-display
    ///     plumbing. Used by the sessions list to render "Chrome 148 / macOS"
    ///     instead of "GB User N" -- same identity-display fix the visitor
    ///     list got in <see cref="WidgetRenderHelpers.ProjectAsVisitors"/>.
    /// </summary>
    public static async Task<Dictionary<string, string?>> LoadUserAgentLookupAsync(
        this IDashboardEventStore store,
        int limit = 500)
    {
        var lookup = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            var top = await store.GetTopBotsAsync(
                count: limit,
                startTime: DateTime.UtcNow.AddHours(-24),
                endTime: DateTime.UtcNow,
                audienceFilter: "all");
            foreach (var entry in top)
                lookup[entry.PrimarySignature] = entry.UserAgent;
        }
        catch
        {
            // store unavailable -- caller falls through to cache-only resolution
        }
        return lookup;
    }

    /// <summary>
    ///     Resolve a session's raw UA in order of preference: the in-memory
    ///     aggregate cache (write-through, freshest), then the precomputed
    ///     <see cref="LoadUserAgentLookupAsync"/> dictionary. Returns null
    ///     when no UA is known anywhere -- SignatureDisplayName.Resolve then
    ///     falls back to the legacy country/family composite.
    /// </summary>
    public static string? ResolveUserAgent(
        this Dictionary<string, string?> userAgentLookup,
        SignatureAggregateCache? cache,
        string signature)
    {
        if (cache is not null && cache.TryGet(signature, out var agg) && !string.IsNullOrEmpty(agg?.UserAgent))
            return agg.UserAgent;
        return userAgentLookup.TryGetValue(signature, out var ua) ? ua : null;
    }
}
