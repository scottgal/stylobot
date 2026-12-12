using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Mostlylucid.BotDetection.UI.Configuration;

namespace Mostlylucid.BotDetection.UI.TagHelpers;

/// <summary>
///     Mounts the StyloBot HTMX + SignalR live-updates coordinator.
///     Place this tag at the bottom of your page (before <c>&lt;/body&gt;</c>) to enable
///     live updates for any StyloBot widget partials on the page.
///     <para>
///     Emits a single static <c>&lt;link&gt;</c> and a single static <c>&lt;script src&gt;</c>
///     against the FOSS UI package's vendored assets -- no inline script or style.
///     Configuration (base path, hub URL, debounce, cooldown, refresh interval) is
///     passed to the JS via <c>data-*</c> attributes on the script tag and read by
///     the coordinator at startup via <c>document.currentScript.dataset</c>.
///     </para>
///     <para>
///     Requires HTMX and the SignalR client to be loaded before this tag. Each
///     widget partial declares <c>data-sb-widget</c> and <c>data-sb-depends</c> so the
///     coordinator knows which widgets to refresh when a beacon arrives.
///     </para>
/// </summary>
/// <example>
///     <code>
///     &lt;script src="/_content/Mostlylucid.BotDetection.UI/vendor/js/htmx.min.js"&gt;&lt;/script&gt;
///     &lt;script src="/_content/Mostlylucid.BotDetection.UI/vendor/js/signalr.min.js"&gt;&lt;/script&gt;
///     &lt;sb-live-updates /&gt;
///     </code>
/// </example>
[HtmlTargetElement("sb-live-updates", TagStructure = TagStructure.WithoutEndTag)]
public class SbLiveUpdatesTagHelper : TagHelper
{
    // Request-keyed dedupe across render contexts (see the guard in Process —
    // the Items-key guard alone didn't survive the site's synthetic-context renders).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _emittedRequests = new();
    private const int MaxTrackedRequests = 4096;

    private const string AssetCssPath       = "/_content/Mostlylucid.BotDetection.UI/vendor/css/sb-live-updates.css";
    private const string PolicyStackCardCssPath = "/_content/Mostlylucid.BotDetection.UI/css/sb-policy-stack-card.css";
    private const string AssetJsPath        = "/_content/Mostlylucid.BotDetection.UI/vendor/js/sb-live-updates.js";
    private const string DashboardPageScriptPath = "/_content/Mostlylucid.BotDetection.UI/js/sb-dashboard-page.js";
    private const string HtmxScriptPath     = "/_content/Mostlylucid.BotDetection.UI/vendor/js/htmx.min.js";
    private const string SignalRScriptPath  = "/_content/Mostlylucid.BotDetection.UI/vendor/js/signalr.min.js";
    private const string IdiomorphScriptPath = "/_content/Mostlylucid.BotDetection.UI/vendor/js/idiomorph-ext.min.js";
    private const string TooltipPortalPath  = "/_content/Mostlylucid.BotDetection.UI/vendor/js/sb-tooltip-portal.js";
    private const string PolicyStackRealtimePath = "/_content/Mostlylucid.BotDetection.UI/vendor/js/policy-stack-realtime.js";
    private const string PolicyStackEditPath     = "/_content/Mostlylucid.BotDetection.UI/vendor/js/policy-stack-edit.js";
    private const string PolicyStackReorderPath  = "/_content/Mostlylucid.BotDetection.UI/vendor/js/policy-stack-reorder.js";
    private const string PolicyStackTabsPath     = "/_content/Mostlylucid.BotDetection.UI/vendor/js/policy-stack-tabs.js";

    // Module Version Id changes every build, so appending it as a query string
    // forces CDNs and browser caches to fetch the new asset after a deploy.
    // Without this, Cloudflare's max-age=14400 default served a 4-hour-old JS
    // to clients after a deploy, silently bypassing newly-shipped fixes.
    private static readonly string AssetVersion =
        typeof(SbLiveUpdatesTagHelper).Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 12);

    private readonly IHttpContextAccessor? _httpContextAccessor;
    public SbLiveUpdatesTagHelper(
        IHttpContextAccessor? httpContextAccessor = null,
        StyloBotDashboardOptions? options = null)
    {
        _httpContextAccessor = httpContextAccessor;
        _options = options;
    }

    private readonly StyloBotDashboardOptions? _options;

    [ViewContext] [HtmlAttributeNotBound] public ViewContext? ViewContext { get; set; }

    /// <summary>Override the SignalR hub URL. Defaults to the configured HubPath.</summary>
    [HtmlAttributeName("hub-url")]
    public string? HubUrl { get; set; }

    /// <summary>Override the base path for partial endpoints. Defaults to configured BasePath.</summary>
    [HtmlAttributeName("base-path")]
    public string? BasePath { get; set; }

    /// <summary>Debounce interval in milliseconds. Defaults to 500.</summary>
    [HtmlAttributeName("debounce")]
    public int DebounceMs { get; set; } = 500;

    /// <summary>
    ///     Override the user-active cooldown window in milliseconds. Defaults to
    ///     <see cref="StyloBotDashboardOptions.UserActiveCooldownMs"/> (3000).
    ///     Lower values risk the late-arriving-OOB clobber race; raise only if you
    ///     see operators losing filter state under genuine SignalR-storm conditions.
    /// </summary>
    [HtmlAttributeName("cooldown")]
    public int? CooldownMs { get; set; }

    /// <summary>Periodic refresh interval in seconds. Set to 0 to disable. Defaults to 30.</summary>
    [HtmlAttributeName("refresh-interval")]
    public int RefreshInterval { get; set; } = 30;

    /// <summary>Show a connection status indicator. Defaults to true.</summary>
    [HtmlAttributeName("show-status")]
    public bool ShowStatus { get; set; } = true;

    /// <summary>Show refresh controls on a server-rendered dashboard page.</summary>
    [HtmlAttributeName("refresh-controls")]
    public bool RefreshControls { get; set; }

    /// <summary>
    ///     When true (default) the tag helper emits the vendored
    ///     <c>htmx.min.js</c> + <c>signalr.min.js</c> scripts before the
    ///     coordinator script. Both are required by the coordinator + by the
    ///     OOB-swap pipeline; emitting them here means a host that drops
    ///     <c>&lt;sb-live-updates /&gt;</c> gets a complete bundle and the
    ///     dashboard never fails with "ReferenceError: htmx is not defined"
    ///     or "signalR client not loaded" simply because the host layout
    ///     forgot the script tags.
    ///     <para>
    ///         Set <c>false</c> in hosts that ship their own htmx + signalR
    ///         (e.g. a marketing site with a centrally-vendored bundle). The
    ///         FOSS scripts install module-level globals; loading them twice
    ///         is safe but wastes bytes.
    ///     </para>
    /// </summary>
    [HtmlAttributeName("include-vendor-scripts")]
    public bool IncludeVendorScripts { get; set; } = true;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var pushEnabled = _options?.EnablePushUpdates ?? false;
        var httpContext = _httpContextAccessor?.HttpContext ?? ViewContext?.HttpContext;
        output.TagName = null;

        if (RefreshControls && !pushEnabled && httpContext is not null &&
            httpContext.Items.TryAdd("StyloBot.Dashboard.RefreshControls", true))
        {
            var request = httpContext.Request;
            var href = System.Net.WebUtility.HtmlEncode(request.QueryString.HasValue ? request.QueryString.Value : "?");
            output.Content.AppendHtml($"""
                <div class="flex flex-wrap justify-end gap-2 py-2" data-sb-page-refresh>
                    <a href="{href}" class="btn btn-ghost btn-xs" hx-boost="false">Refresh</a>
                    <button type="button" class="btn btn-ghost btn-xs" data-sb-auto-refresh
                            aria-pressed="false" hidden>Auto-refresh every minute</button>
                </div>
                """);
        }

        var basePath = BasePath ?? _options?.BasePath.TrimEnd('/') ?? "/_stylobot";
        var hubUrl = HubUrl ?? _options?.HubPath ?? $"{basePath}/hub";
        var cooldownMs = CooldownMs ?? _options?.UserActiveCooldownMs ?? 3000;
        var refreshMs = RefreshInterval * 1000;
        var nonce = httpContext?.Items["CspNonce"]?.ToString();
        var nonceAttr = !string.IsNullOrEmpty(nonce) ? $" nonce=\"{nonce}\"" : "";

        // Per-request emission guard (P0 2026-08-13, hardened 2026-08-19): the dashboard
        // shell and the page view both emit <sb-live-updates /> (e.g. Traffic/Index.cshtml
        // + the dashboard shell Index.cshtml + _TrafficPanels), so an unguarded page
        // emitted duplicates — every script instance opened its OWN SignalR hub connection
        // and the duplicated id="sb-live-toggle" broke the pause toggle. The first
        // invocation wins; later invocations render nothing. Params are page-uniform (hub
        // URL + base path come from the same options), so the first instance's config
        // applies. No HttpContext (tag-helper unit tests) skips the guard.
        //
        // The Items-key guard ALONE was insufficient: the site's render pipeline renders
        // partials through a synthetic DefaultHttpContext (RazorViewRenderer), so the key
        // never propagated and the traffic page emitted THREE vendor script trios —
        // verified live 2026-08-19: the double/triple htmx init broke the hx-post form
        // interception (period pills fell through to the native POST+302 full reload).
        // Keyed on the request's TraceIdentifier (shared across synthetic contexts),
        // bounded (the entry is removed when the counter exceeds the cap).
        if (httpContext is not null)
        {
            var traceId = httpContext.TraceIdentifier;
            if (!string.IsNullOrEmpty(traceId) && !_emittedRequests.TryAdd(traceId, 0))
                return;
            if (_emittedRequests.Count > MaxTrackedRequests)
                _emittedRequests.Clear();
        }

        // Vendored stylesheet -- contains the [data-sb-widget] containment + view-
        // transition opt-out rule. Inline <style> would force unsafe-inline in the
        // CSP; the <link> reference stays self-hosted and nonceable.
        output.Content.AppendHtml($@"<link rel=""stylesheet"" href=""{AssetCssPath}?v={AssetVersion}"" />");

        // A9 -- Policy Stack 3-band card + scope-group accordion + Owned/Effective
        // tab styling. Pure CSS, daisyUI hsl(var(--...)) tokens, no JS. Replaces
        // the deleted source/mode/verdict pill rules from the old _RuleRow design.
        // Spec: docs/superpowers/specs/2026-06-24-policy-stack-3band-card-design.md
        output.Content.AppendHtml($@"<link rel=""stylesheet"" href=""{PolicyStackCardCssPath}?v={AssetVersion}"" />");

        // Vendor scripts -- htmx + signalR client. Both are dependencies of the
        // coordinator below; emitting them here means the host doesn't have to
        // remember the docstring example's two extra script tags. Hosts that
        // ship their own htmx / signalR bundle can suppress with
        // include-vendor-scripts="false". Per the strict-CSP setup the script
        // tags carry the same nonce as the rest of the live-update stack.
        // The host layout may already ship htmx + signalR for every page (the site's
        // _Layout does — its own copies are the single source there). Hosts opt out via
        // StyloBotDashboardOptions.SuppressVendorScripts — the attribute overrides.
        var suppressVendor = _options?.SuppressVendorScripts ?? false;
        if (IncludeVendorScripts && !suppressVendor)
        {
            output.Content.AppendHtml($@"<script defer src=""{HtmxScriptPath}?v={AssetVersion}""{nonceAttr}></script>");
            if (pushEnabled)
                output.Content.AppendHtml($@"<script defer src=""{SignalRScriptPath}?v={AssetVersion}""{nonceAttr}></script>");
        }

        // Idiomorph -- official htmx extension that swaps DOM in place via a morph
        // algorithm (unchanged nodes are left alone, only deltas mutate). Combined
        // with hx-swap-oob="morph:innerHTML" on the server-side OOB fragments this
        // is the "mutate on update, don't replace" half of the live-updates design.
        // Self-hosted from the package's vendor/js so no CDN dependency.
        output.Content.AppendHtml($@"<script defer src=""{IdiomorphScriptPath}?v={AssetVersion}""{nonceAttr}></script>");

        // Tooltip portal: clones .tooltip[data-tip] hovers into a body-level
        // fixed-position layer so daisyUI tooltips escape any clip ancestor
        // (overflow-x-auto on table wrappers, overflow:hidden on card chrome).
        // Without this the cell tooltips were chopped at table edges across
        // the dashboard.
        output.Content.AppendHtml($@"<script defer src=""{TooltipPortalPath}?v={AssetVersion}""{nonceAttr}></script>");

        if (ShowStatus && pushEnabled)
        {
            // Live-updates toggle + status dot. The button is the operator's
            // off-switch for the SignalR connection -- pressing it sets
            // localStorage['sb:live-updates']='paused' and the coordinator
            // (sb-live-updates.js) refuses to fire any flush until it's set
            // back to 'live'. The status dot inside the button reflects the
            // SignalR connection state (connected / connecting / disconnected
            // / paused). Both the toggle and the status dot live in the same
            // span so they sit together in the dashboard header without extra
            // markup from the caller.
            output.Content.AppendHtml(
                "<button type=\"button\" id=\"sb-live-toggle\" " +
                "class=\"inline-flex items-center gap-1.5 text-[10px] font-medium px-2 py-0.5 rounded-md " +
                "bg-base-200 hover:bg-base-300 text-base-content/60 hover:text-base-content border border-base-300/60\" " +
                "data-state=\"live\" title=\"Live updates: on (click to pause)\" " +
                "aria-label=\"Toggle live updates\">" +
                "<span id=\"sb-connection-status\" class=\"w-2 h-2 rounded-full sb-disconnected\" " +
                "style=\"display:inline-block\"></span>" +
                "<span id=\"sb-live-toggle-label\">LIVE</span>" +
                "</button>\n");
        }

        if (pushEnabled)
        {
            var basePathAttr = System.Web.HttpUtility.HtmlAttributeEncode(basePath);
            var hubUrlAttr = System.Web.HttpUtility.HtmlAttributeEncode(hubUrl);
            output.Content.AppendHtml(
                $@"<script defer src=""{AssetJsPath}?v={AssetVersion}""" +
                $@" data-base-path=""{basePathAttr}""" +
                $@" data-hub-url=""{hubUrlAttr}""" +
                $@" data-debounce=""{DebounceMs}""" +
                $@" data-cooldown=""{cooldownMs}""" +
                $@" data-refresh-interval=""{refreshMs}""{nonceAttr}></script>");
            output.Content.AppendHtml(
                $@"<script defer src=""{PolicyStackRealtimePath}?v={AssetVersion}""" +
                $@" data-hub-url=""{hubUrlAttr}""{nonceAttr}></script>");
        }
        else
        {
            output.Content.AppendHtml($@"<script defer src=""{DashboardPageScriptPath}?v={AssetVersion}""{nonceAttr}></script>");
        }

        // C6 -- Policy Stack expression editor. The script is a no-op when
        // no .sb-policy-stack-edit-row elements are present on the page, so
        // it's safe to emit unconditionally alongside the realtime beacon.
        // Self-mounts on DOMContentLoaded + on every htmx:afterSwap so the
        // pencil-button HTMX swaps pick up edit affordances automatically.
        output.Content.AppendHtml(
            $@"<script defer src=""{PolicyStackEditPath}?v={AssetVersion}""{nonceAttr}></script>");

        // C7 -- Policy Stack drag-drop reorder + source-pill navigation.
        // Same self-mount lifecycle as the edit script: no-op when no
        // [data-policy-stack-reorder-scope] container is present, so the
        // single tag here covers every page that opts into the stack
        // control regardless of whether the operator has dashboard-write
        // (the drag handle itself is server-gated by canEdit).
        output.Content.AppendHtml(
            $@"<script defer src=""{PolicyStackReorderPath}?v={AssetVersion}""{nonceAttr}></script>");

        // A8 -- Policy Stack scope-group accordion + Owned/Effective tab JS.
        // Two document-level click listeners (event-delegated) drive the
        // _StackScopeGroup partial's disclosure caret + tab pair so SignalR
        // OOB swaps don't have to re-bind handlers. No-op when no
        // [data-scope-group] / .sb-policy-scope-group-disclosure target
        // exists on the page, so safe to emit unconditionally alongside
        // the other policy-stack scripts.
        output.Content.AppendHtml(
            $@"<script defer src=""{PolicyStackTabsPath}?v={AssetVersion}""{nonceAttr}></script>");
    }
}
