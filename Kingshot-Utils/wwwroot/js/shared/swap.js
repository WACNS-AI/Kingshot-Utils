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
    if (next.title) {
        document.title = next.title;
    }
    // Whatever the listeners do, the reader keeps their place. The caller moves focus once this returns.
    try {
        announceSwapped(main);
    } finally {
        window.scrollTo(x, y);
    }
    // The new content may use a feature this page did not need until now (a table that was only a "fetching" notice a moment ago).
    // The new page names its modules like any page; the ones missing here are loaded, and set up what is already on the page.
    loadMissingModules(next);
    return true;
}

// A listener that throws never breaks a swap.
function announceSwapped(main) {
    try {
        document.dispatchEvent(new CustomEvent("ks:swapped", { detail: main }));
    } catch (e) { /* the swap itself is done */ }
}

function loadMissingModules(next) {
    try {
        const loaded = new Set(Array.prototype.map.call(
            document.querySelectorAll('script[type="module"][src]'), (s) => new URL(s.getAttribute("src"), window.location.href).href));
        Array.prototype.forEach.call(next.querySelectorAll('script[type="module"][src]'), (s) => {
            const href = new URL(s.getAttribute("src"), window.location.href).href;
            if (href.startsWith(window.location.origin + "/js/") && !loaded.has(href)) {
                loaded.add(href);
                const tag = document.createElement("script"); // keeps later swaps from loading it again
                tag.type = "module";
                tag.src = href;
                document.head.appendChild(tag);
            }
        });
    } catch (e) { /* the content is in; a missing enhancement is not worth a failure */ }
}
