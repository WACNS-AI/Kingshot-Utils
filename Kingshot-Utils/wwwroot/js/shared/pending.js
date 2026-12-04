// What the page, the retry-after reload and the fetching poller share about a notice that waits for data.

// The notices that wait for data: a Pending notice, and the result of a Refresh press that is still updating (it carries the
// same data-fetching-key attributes). The first is on a page whose data is being fetched, the second on a page that has it.
export const UPDATING = '[data-refresh-result="pending"][data-fetching-key]';

export const reloadKey = "ks-auto-reload:" + window.location.pathname + window.location.search;

export const pendingNotices = (root) => root.querySelectorAll('[data-problem="Pending"], ' + UPDATING);

// True when scripts can poll for every pending notice on the page (there is at least one, and each has a key).
export function pollable(root) {
    if (!window.fetch || !window.DOMParser) {
        return false;
    }
    const list = pendingNotices(root);
    if (!list.length) {
        return false;
    }
    for (let i = 0; i < list.length; i++) {
        if (!list[i].getAttribute("data-fetching-key")) {
            return false;
        }
    }
    return true;
}

export function showStalled(notice) {
    if (!notice) {
        return;
    }
    const stalled = notice.getAttribute("data-stalled-text");
    // A Refresh press's result message is the text itself; a fetching notice keeps its text in .notice-text.
    const text = notice.querySelector(".notice-text") || (notice.hasAttribute("data-refresh-result") ? notice : null);
    if (stalled && text) {
        text.textContent = stalled;
    }
    enableReload(notice);
}

export function enableReload(notice) {
    const button = notice.querySelector("[data-reload]");
    if (button && button.hidden) {
        button.hidden = false;
        button.addEventListener("click", () => {
            try {
                window.sessionStorage.removeItem(reloadKey);
            } catch (e) { /* storage blocked */ }
            window.location.reload();
        });
    }
}
