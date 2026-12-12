(() => {
    'use strict';

    if (window.sbDashboardPageLoaded) return;
    window.sbDashboardPageLoaded = true;

    const preference = `sb:auto-refresh:${window.location.pathname}`;
    let enabled = false;
    let timer;

    function updateToggle() {
        const toggle = document.querySelector('[data-sb-auto-refresh]');
        if (!toggle) return;
        toggle.hidden = false;
        toggle.setAttribute('aria-pressed', String(enabled));
    }

    function setEnabled(value) {
        enabled = value;
        updateToggle();
        window.clearInterval(timer);
        if (!enabled) return;

        timer = window.setInterval(() => {
            if (document.visibilityState !== 'visible' || document.querySelector('dialog[open]') ||
                !document.querySelector('[data-sb-auto-refresh]') ||
                document.activeElement?.matches('input, select, textarea, [contenteditable]')) return;
            window.location.reload();
        }, 60_000);
    }

    try {
        setEnabled(window.sessionStorage.getItem(preference) === 'true');
    } catch {
        setEnabled(false);
    }
    document.addEventListener('htmx:afterSwap', updateToggle);
    document.addEventListener('click', (event) => {
        if (!(event.target instanceof Element) || event.defaultPrevented || event.button !== 0 ||
            event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;

        if (event.target.closest('[data-sb-auto-refresh]')) {
            setEnabled(!enabled);
            try {
                window.sessionStorage.setItem(preference, String(enabled));
            } catch {
                // The timer still works on the current page when storage is unavailable.
            }
            return;
        }

        if (event.target.closest('a, button, input, select, textarea, label, [hx-get], [hx-post]')) return;
        const href = event.target.closest('[data-href]')?.dataset.href;
        if (!href) return;
        const url = new URL(href, window.location.href);
        if (url.origin === window.location.origin) window.location.assign(url.href);
    });
})();
