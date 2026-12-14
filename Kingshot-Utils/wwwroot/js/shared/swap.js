// Replaces the page content with the one from a fetched page (a refresh answer, a page the fetching poller waited for).
import { pendingNotices } from "./pending.js";

// True when a page's own pollers carry everything that makes it ask to be reloaded: every waiting notice is one the fetching
// poller handles, and what is left (nothing waiting) is a claim run the claim poller follows. Such a page is swapped in, not navigated to.
function pollersHandle(root) {
    if (!window.fetch || !window.DOMParser) {
        return false;
    }
    const list = pendingNotices(root);
    for (let i = 0; i < list.length; i++) {
        if (!list[i].getAttribute("data-fetching-key")) {
            return false;
        }
    }
    return list.length > 0 || !!root.querySelector('[data-claim-run][data-claim-status="queued"], [data-claim-run][data-claim-status="running"]');
}

// Replaces #main with the one in the page html (fetched from this site), keeping the scroll position, then announces it with
// ks:swapped: every module that wires up page content listens for that and enhances what came in. Returns true when it swapped.
// A page that cannot be swapped in navigates to url instead and returns null, or, when fromPoller is set, returns false for a
// page without #main and lets the poller decide. A page that wants to reload itself later (a retry-after meta) is navigated to
// too, unless every pending notice on it is one the poller handles.
export function swapMain(html, url, fromPoller) {
    const next = new DOMParser().parseFromString(html, "text/html");
    const fresh = next.getElementById("main");
    const main = document.getElementById("main");
    if (!fresh || !main) {
        if (fromPoller) {
            return false;
        }
        window.location.assign(url);
        return null;
    }
    if (next.querySelector('meta[name="retry-after"]') && !(fromPoller && pollersHandle(next))) {
        window.location.assign(url);
        return null;
    }
    const x = window.scrollX, y = window.scrollY;
    main.innerHTML = fresh.innerHTML;
    main.removeAttribute("aria-busy");
    const strip = syncSourceStatus(next, main);
    if (next.title) {
        document.title = next.title;
    }
    // Whatever the listeners do, the reader keeps their place. The caller moves focus once this returns.
    try {
        announceSwapped(main);
        if (strip) {
            announceSwapped(strip); // the strip's <time data-local> gets the viewer's local time like the content
        }
    } finally {
        window.scrollTo(x, y);
    }
    // The new content may use a feature this page did not need until now (a table that was only a "fetching" notice a moment ago).
    // The new page names its modules like any page; the ones missing here are loaded, and set up what is already on the page.
    loadMissingModules(next);
    return true;
}

// The "live updates are paused" strip sits above #main, not inside it, so replacing #main alone leaves it stale. Makes the live page's
// strip match the fetched page's: replaced when both have one, added before #main when only the new page has one, removed when only
// the old page has one. Returns the strip now on the page when it was replaced or added (it needs its local-time pass), else null.
function syncSourceStatus(next, main) {
    try {
        const sel = ".k-source-status";
        const incoming = next.querySelector(sel);
        const current = document.querySelector(sel);
        if (incoming) {
            const copy = document.importNode(incoming, true);
            if (current) {
                current.replaceWith(copy);
            } else if (main.parentNode) {
                main.parentNode.insertBefore(copy, main);
            }
            return copy;
        }
        if (current) {
            current.remove();
        }
    } catch (e) { /* the strip is a courtesy; the swap goes on */ }
    return null;
}

// A listener that throws never breaks a swap.
function announceSwapped(main) {
    try {
        document.dispatchEvent(new CustomEvent("ks:swapped", { detail: main }));
    } catch (e) { /* the swap itself is done */ }
}

// A module counts as loaded by its path alone: the same file with another ?v= (this tab is older than a deploy) is still the
// module the page already runs, and a second copy beside it would wire everything twice. k/core.js is never loaded from a swap.
function loadMissingModules(next) {
    try {
        const pathOf = (src) => new URL(src, window.location.href).pathname;
        const loaded = new Set(Array.prototype.map.call(document.querySelectorAll('script[type="module"][src]'), (s) => pathOf(s.getAttribute("src"))));
        Array.prototype.forEach.call(next.querySelectorAll('script[type="module"][src]'), (s) => {
            const path = pathOf(s.getAttribute("src"));
            if (path.startsWith("/js/") && path !== "/js/k/core.js" && !loaded.has(path)) {
                loaded.add(path);
                const tag = document.createElement("script"); // keeps later swaps from loading it again
                tag.type = "module";
                tag.src = new URL(s.getAttribute("src"), window.location.href).href;
                document.head.appendChild(tag);
            }
        });
    } catch (e) { /* the content is in; a missing enhancement is not worth a failure */ }
}
