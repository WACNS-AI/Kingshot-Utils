// Fetching notice: ask /refresh/status until the data is ready, then swap the page content in.
// The notice (from _ApiProblem) carries data-fetching-key, data-poll-seconds and data-poll-max. One poller runs at a time,
// for the first notice still waiting. It gives up (showStalled: the text and the try-again button) after data-poll-max
// checks, after 3 failed status checks in a row, or after 3 failed page fetches (these are not reset by a good status check).
// A page that shows "fetching" again after being swapped in starts a fresh poller, but at most MAX_AUTO_SWAPS swaps happen
// per page load. Its text for "not found" and "unavailable" comes from the notice itself.
import { UPDATING, enableReload, showStalled } from "./pending.js";
import { swapMain } from "./swap.js";
import { multiplier, pauseHidden } from "./lowdata.js";

const MAX_AUTO_SWAPS = 5;
let autoSwaps = 0;
let polling = false;
let pollTimer = null;
let currentRun = null; // the one poller that may act; a reply that comes back for an older one is ignored
let visibleListener = null; // low-data mode: waiting for the tab to come back before the next check

function intAttr(el, name, fallback, min, max) {
    const n = parseInt(el.getAttribute(name), 10);
    return isNaN(n) ? fallback : Math.min(Math.max(n, min), max);
}

export function stopPolling() {
    polling = false;
    currentRun = null;
    if (visibleListener !== null) {
        document.removeEventListener("visibilitychange", visibleListener);
        visibleListener = null;
    }
    if (pollTimer !== null) {
        clearTimeout(pollTimer);
        pollTimer = null;
    }
}

function giveUp(run) {
    if (run !== currentRun) {
        return;
    }
    stopPolling();
    if (document.body.contains(run.notice)) {
        showStalled(run.notice);
    }
}

function pollLater(run) {
    if (!polling || run !== currentRun) {
        return;
    }
    if (waitWhileHidden(run)) {
        return;
    }
    pollTimer = setTimeout(() => {
        pollTimer = null;
        // The tab may have been hidden since the timer was armed: check again before asking.
        if (waitWhileHidden(run)) {
            return;
        }
        pollOnce(run);
    }, run.seconds * 1000);
}

// Low-data mode: a hidden tab asks nothing; the next check is armed when it is shown again. True when it is waiting.
function waitWhileHidden(run) {
    if (!pauseHidden() || !document.hidden) {
        return false;
    }
    if (visibleListener === null) {
        visibleListener = () => {
            if (!document.hidden) {
                document.removeEventListener("visibilitychange", visibleListener);
                visibleListener = null;
                pollLater(run);
            }
        };
        document.addEventListener("visibilitychange", visibleListener);
    }
    return true;
}

export function startPolling() {
    if (polling) {
        return; // never two pollers for one page
    }
    const notice = document.querySelector('#main [data-fetching-key][data-problem="Pending"], #main ' + UPDATING);
    if (!notice || !notice.getAttribute("data-fetching-key")) {
        return;
    }
    polling = true;
    // Low-data mode: check less often (the delay grows, the number of checks shrinks, so the total wait is about the same).
    const slower = multiplier();
    currentRun = {
        notice,
        key: notice.getAttribute("data-fetching-key"),
        updating: notice.hasAttribute("data-refresh-result"),
        seconds: intAttr(notice, "data-poll-seconds", 2, 1, 30) * slower,
        max: slower > 1 ? Math.max(5, Math.ceil(intAttr(notice, "data-poll-max", 30, 1, 120) / slower)) : intAttr(notice, "data-poll-max", 30, 1, 120),
        tries: 0,
        statusErrors: 0,
        pageFailures: 0
    };
    pollLater(currentRun);
}

function pollOnce(run) {
    if (!polling || run !== currentRun) {
        return;
    }
    if (!document.body.contains(run.notice)) {
        stopPolling(); // the notice left the page: nothing to wait for
        return;
    }
    if (run.tries >= run.max) {
        giveUp(run);
        return;
    }
    run.tries++;
    fetch("/refresh/status?resourceKey=" + encodeURIComponent(run.key), {
        credentials: "same-origin",
        cache: "no-store",
        headers: { "Accept": "application/json" }
    }).then((response) => {
        if (!response.ok) {
            throw new Error("status " + response.status);
        }
        return response.json();
    }).then((body) => {
        run.statusErrors = 0;
        try {
            onState(run, body && body.state);
        } catch (e) {
            giveUp(run);
        }
    }, () => {
        run.statusErrors++;
        if (run.statusErrors >= 3) {
            giveUp(run);
        } else {
            pollLater(run);
        }
    });
}

function onState(run, state) {
    if (run !== currentRun) {
        return;
    }
    // A Refresh press that is still updating is over as soon as the key is no longer in flight, whatever it ended as: the page
    // without the flag shows what there is.
    if (state === "ready" || (run.updating && state !== "pending")) {
        loadReadyPage(run);
    } else if (state === "notfound" || state === "unavailable") {
        finishNotice(run.notice, state);
        stopPolling();
        startPolling(); // the next notice still waiting, if any, with a fresh count
    } else {
        pollLater(run);
    }
}

function finishNotice(notice, state) {
    const text = notice.querySelector(".notice-text");
    const message = notice.getAttribute(state === "notfound" ? "data-notfound-text" : "data-unavailable-text");
    if (text && message) {
        text.textContent = message;
    }
    notice.setAttribute("data-problem", state === "notfound" ? "NotFound" : "Unavailable");
    notice.classList.remove("notice--wait");
    notice.classList.add(state === "notfound" ? "notice--error" : "notice--warn");
    enableReload(notice);
}

function pageFailed(run) {
    run.pageFailures++;
    if (run.pageFailures >= 3) {
        giveUp(run);
    } else {
        pollLater(run);
    }
}

function loadReadyPage(run) {
    if (autoSwaps >= MAX_AUTO_SWAPS) {
        giveUp(run);
        return;
    }
    autoSwaps++;
    // The page as it is without the refresh flag: the result message that sent us here is not part of it.
    const url = withoutFlag(window.location.href);
    fetch(url, {
        credentials: "same-origin",
        cache: "no-store",
        headers: { "Accept": "text/html" }
    }).then((response) => {
        if (!response.ok) {
            throw new Error("page " + response.status);
        }
        return response.text();
    }).then((html) => {
        if (run !== currentRun) {
            return;
        }
        let swapped = null;
        try {
            swapped = swapMain(html, url, true);
        } catch (e) {
            swapped = false;
        }
        if (swapped === true) {
            if (url !== window.location.href && window.history && window.history.replaceState) {
                window.history.replaceState(window.history.state, "", url); // a reload no longer shows the message
            }
            stopPolling();
            startPolling();
        } else if (swapped === false) {
            pageFailed(run);
        } else {
            stopPolling(); // swapMain navigated to the page
        }
    }, () => {
        if (run === currentRun) {
            pageFailed(run);
        }
    });
}

function withoutFlag(href) {
    try {
        const u = new URL(href, window.location.href);
        u.searchParams.delete("refreshed");
        return u.toString();
    } catch (e) {
        return href;
    }
}
