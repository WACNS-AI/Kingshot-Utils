// Loaded in <head> before the page paints: marks that scripts run, so script-only UI can hide its no-script fallbacks.
document.documentElement.classList.add("js");

// The header strip's dismissal (js/k/strip.js has the rule and the x): applied here too, before the first paint, so a strip the visitor
// hid never shows and then jumps away. The layout writes the meta only when the strip is on the page and can be dismissed.
try {
    const hours = Number(document.querySelector('meta[name="k-strip-dismiss-hours"]')?.content) || 0;
    const stored = hours > 0 ? localStorage.getItem("ks_strip_hidden") : null;
    const since = Date.now() - Number(stored) * 1000;
    if (stored && since >= 0 && since < hours * 3600000) document.documentElement.classList.add("k-strip-hidden");
} catch (e) {
    // No storage: the strip shows, and strip.js decides as before.
}

// A cross-document view transition can be cut short: the other page does not opt in yet (its stylesheet is still loading at reveal,
// or it is an admin page), the navigation is interrupted, or reduced motion switches it off. That is expected, but each of the
// transition's promises then rejects ("InvalidStateError: Transition was aborted ... opt-in disabled"), and an unhandled rejection
// is reported as a page error. pagereveal fires at the new page's first render, before any deferred module has run, so the
// handlers live here, in the head, and give every promise a handler.
(() => {
    const swallow = (t) => {
        for (const key of ["ready", "finished", "updateCallbackDone"]) {
            try {
                t[key].then(undefined, () => {});
            } catch (e) {
                // A transition that is already gone has nothing left to report.
            }
        }
    };
    for (const type of ["pageswap", "pagereveal"]) addEventListener(type, (e) => e.viewTransition && swallow(e.viewTransition));

    // Chromium can also drop the new page's inbound transition at reveal (its opt-in not resolved yet): pagereveal then carries no
    // viewTransition, so nothing above can reach the transition, yet its promises still reject, unhandled. Only that rejection (the
    // browser's own InvalidStateError from an aborted transition) is marked handled; every other unhandled rejection still reports.
    addEventListener("unhandledrejection", (e) => {
        const r = e.reason;
        if (r instanceof DOMException && r.name === "InvalidStateError" && r.message.startsWith("Transition was aborted")) e.preventDefault();
    });
})();
