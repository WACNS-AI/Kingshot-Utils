// Loaded in <head> before the page paints: marks that scripts run, so script-only UI can hide its no-script fallbacks.
document.documentElement.classList.add("js");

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
})();
