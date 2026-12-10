// The header strip's dismiss (S7-b, js/k/strip.js). The x hides the strip and stores the time (unix seconds) in localStorage under
// ks_strip_hidden; the strip stays hidden until data-dismiss-hours has passed, then it returns. The countdown is js/k/countdown.js and
// the chips are plain links, so nothing else lives here. Storage that cannot be read or written (private mode) changes nothing: the strip
// shows. A stored time in the future (a clock that moved back) does not hide it. Nothing is sent anywhere.
const KEY = "ks_strip_hidden";
const SELECTOR = "[data-day-strip]";
const HOUR_MS = 3600000;

// True while the stored dismissal is recent enough: at least 0 and less than `hours` old.
export function hiddenNow(stored, hours, nowMs) {
    const at = Number(stored);
    if (!stored || !Number.isFinite(at) || !(hours > 0)) {
        return false;
    }
    const since = nowMs - at * 1000;
    return since >= 0 && since < hours * HOUR_MS;
}

function read() {
    try {
        return window.localStorage.getItem(KEY);
    } catch {
        return null;
    }
}

function write(value) {
    try {
        window.localStorage.setItem(KEY, value);
    } catch {
        // no storage: the strip is dismissed for this page only
    }
}

for (const strip of document.querySelectorAll(SELECTOR)) {
    const hours = Number(strip.getAttribute("data-dismiss-hours")) || 0;
    if (hiddenNow(read(), hours, Date.now())) {
        strip.hidden = true;
        continue;
    }
    const button = strip.querySelector("[data-day-strip-dismiss]");
    if (!button) {
        continue;
    }
    button.addEventListener("click", () => {
        write(String(Math.floor(Date.now() / 1000)));
        strip.hidden = true;
    });
}
