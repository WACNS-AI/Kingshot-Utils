// Header strip dismiss (S7-b): the x stores unix seconds in localStorage under ks_strip_hidden. The strip stays hidden for
// data-dismiss-hours, then returns. Storage errors and a future time (a clock moved back) change nothing.
const KEY = "ks_strip_hidden";

export function hiddenNow(stored, hours, nowMs) {
    const since = nowMs - Number(stored) * 1000;
    return !!stored && hours > 0 && since >= 0 && since < hours * 3600000;
}

function read() {
    try {
        return window.localStorage.getItem(KEY);
    } catch {
        return null;
    }
}

for (const strip of document.querySelectorAll("[data-day-strip]")) {
    const hours = Number(strip.getAttribute("data-dismiss-hours")) || 0;
    if (hiddenNow(read(), hours, Date.now())) {
        strip.hidden = true;
        continue;
    }
    strip.querySelector("[data-day-strip-dismiss]")?.addEventListener("click", () => {
        try {
            window.localStorage.setItem(KEY, String(Math.floor(Date.now() / 1000)));
        } catch {
            // no storage: hidden for this page only
        }
        strip.hidden = true;
    });
}
