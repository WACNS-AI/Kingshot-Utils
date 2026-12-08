// Core of the v2 shell, on every page: header clocks, local times, the retry-after reload, language auto-submit, copy buttons and
// popover menus. The More sheet is k/sheet.js. Features a page needs on top of it are modules under features/ (or k/), loaded by
// the pages that use them.
import { pollable, reloadKey, showStalled } from "../shared/pending.js";

const lang = document.documentElement.lang || undefined;
// The digit set the server renders with (<html data-num-digits>, with data-num-decimal and data-num-group for the separators): Latin
// in Q1, for Arabic too. "native" would use the language's own digits; it only ever reaches display numbers, never IDs, codes or inputs.
const root = document.documentElement;
const attr = (name) => (typeof root.getAttribute === "function" ? root.getAttribute(name) : null);
const numberStyle = {
    digits: attr("data-num-digits") || "latin",
    decimal: attr("data-num-decimal") || ".",
    group: attr("data-num-group") || ","
};
const digits = numberStyle.digits === "native" ? {} : { numberingSystem: "latn" };

function fmt(options) {
    try {
        return new Intl.DateTimeFormat(lang, Object.assign({}, digits, options));
    } catch (e) {
        return new Intl.DateTimeFormat(undefined, options);
    }
}

// --- Clocks ---
const utcEl = document.getElementById("utc-clock");
const localEl = document.getElementById("local-clock");
const utcFmt = fmt({ hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone: "UTC" });
const localFmt = fmt({ hour: "2-digit", minute: "2-digit", hourCycle: "h23" });
const localDiffers = new Date().getTimezoneOffset() !== 0;

if (localEl && localDiffers) {
    localEl.parentElement.hidden = false;
}

function tick() {
    const now = new Date();
    if (utcEl) {
        utcEl.textContent = utcFmt.format(now);
    }
    if (localEl && localDiffers) {
        localEl.textContent = localFmt.format(now);
    }
}

if (utcEl || localEl) {
    tick();
    setInterval(tick, 1000);
}

// --- <time data-local datetime="..."> -> viewer's local time ---
// data-local="date" shows the date only, "time" the time only, anything else both.
const localFormats = {
    date: fmt({ day: "numeric", month: "short" }),
    time: fmt({ hour: "2-digit", minute: "2-digit" }),
    both: fmt({ weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" })
};
const utcTitle = fmt({ dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });

function localTimes(root) {
    root.querySelectorAll("time[data-local][datetime]").forEach((el) => {
        const when = new Date(el.getAttribute("datetime"));
        if (isNaN(when.getTime())) {
            return;
        }
        const f = localFormats[el.getAttribute("data-local")] || localFormats.both;
        el.textContent = f.format(when);
        if (!el.title) {
            el.title = utcTitle.format(when) + " UTC";
        }
    });
}

// --- <meta name="retry-after" content="N"> -> reload after N seconds ---
// At most MAX_AUTO_RELOADS per URL (counted in sessionStorage); after that the Pending notice shows its data-stalled-text and
// its [data-reload] button (clears the count, reloads). A page without the meta (data arrived) resets the count.
const MAX_AUTO_RELOADS = 12;
// Notices that all carry data-fetching-key are followed by features/poller.js instead (no reload).
const retry = document.querySelector('meta[name="retry-after"]');
if (retry && pollable(document)) {
    // handled by the poller
} else if (retry) {
    const seconds = parseInt(retry.getAttribute("content"), 10);
    let reloads = 0;
    try {
        reloads = parseInt(window.sessionStorage.getItem(reloadKey), 10) || 0;
    } catch (e) { /* storage blocked: no count */ }
    // A card following a claim run polls for it (features/claim-run.js), so the page does not reload under it.
    const claimPolled = !!(window.fetch && window.DOMParser && document.querySelector('[data-claim-run][data-claim-status="queued"], [data-claim-run][data-claim-status="running"]'));
    const armReload = (wait) => {
        wait = Math.min(Math.max(wait, 1), 300);
        setTimeout(() => {
            try {
                window.sessionStorage.setItem(reloadKey, String(reloads + 1));
            } catch (e) { /* storage blocked */ }
            window.location.reload();
        }, wait * 1000);
    };
    if (claimPolled) {
        // The claim module calls this when the run ends: the page's own wait (data-page-retry) takes over again.
        window.kResumeRetryAfter = () => {
            const wait = parseInt(retry.getAttribute("data-page-retry"), 10);
            if (!isNaN(wait) && reloads < MAX_AUTO_RELOADS) {
                armReload(wait);
            } else if (!isNaN(wait)) {
                showStalled(document.querySelector('[data-problem="Pending"]'));
            }
        };
    } else if (!isNaN(seconds) && reloads < MAX_AUTO_RELOADS) {
        armReload(seconds);
    } else if (reloads >= MAX_AUTO_RELOADS) {
        showStalled(document.querySelector('[data-problem="Pending"]'));
    }
} else {
    try {
        window.sessionStorage.removeItem(reloadKey);
    } catch (e) { /* storage blocked */ }
}

// --- Selects that submit their form on change (language switch) ---
// A pointer or picker choice submits at once. Arrow keys fire "change" for every option passed, so a keyboard change
// shows the form's [data-autosubmit-go] button instead (WCAG 3.2.2), and Enter on the select submits.
function submitForm(form) {
    if (form.requestSubmit) {
        form.requestSubmit();
    } else {
        form.submit();
    }
}

function autoSubmits(root) {
    root.querySelectorAll("select[data-autosubmit]").forEach((select) => {
        let viaKeys = false;
        let pending = false;
        select.addEventListener("pointerdown", () => {
            viaKeys = false;
        });
        select.addEventListener("keydown", (e) => {
            if (e.key === "Enter" && pending && select.form) {
                e.preventDefault();
                pending = false;
                submitForm(select.form);
                return;
            }
            if (e.key !== "Tab" && e.key !== "Shift") {
                viaKeys = true;
            }
        });
        select.addEventListener("change", () => {
            const form = select.form;
            if (!form) {
                return;
            }
            if (viaKeys) {
                pending = true;
                const go = form.querySelector("[data-autosubmit-go]");
                if (go) {
                    go.setAttribute("data-shown", "");
                }
                return;
            }
            submitForm(form);
        });
    });
}

// Wires up page content: the document at load, and content swapped in later (shared/swap.js announces it).
function enhance(root) {
    localTimes(root);
    autoSubmits(root);
}

enhance(document);
document.addEventListener("ks:swapped", (e) => enhance(e.detail));

// --- Copy buttons: button[data-copy="value"] ---
// Clipboard API, else a temporary textarea and execCommand. The result is spoken through #copy-status (its data-copied /
// data-copy-failed texts) and the button is marked data-copied for two seconds.
function announce(attribute) {
    const region = document.getElementById("copy-status");
    if (region) {
        region.textContent = region.getAttribute(attribute) || "";
    }
}

function markCopied(button) {
    button.setAttribute("data-copied", "");
    announce("data-copied");
    setTimeout(() => button.removeAttribute("data-copied"), 2000);
}

function copyWithTextarea(text) {
    try {
        const area = document.createElement("textarea");
        area.value = text;
        area.setAttribute("readonly", "");
        area.style.position = "fixed";
        area.style.insetInlineStart = "-9999px";
        document.body.appendChild(area);
        area.select();
        const done = document.execCommand("copy");
        document.body.removeChild(area);
        return done;
    } catch (e) {
        return false;
    }
}

document.addEventListener("click", (e) => {
    const button = e.target && e.target.closest ? e.target.closest("[data-copy]") : null;
    const text = button ? button.getAttribute("data-copy") : null;
    if (!text) {
        return;
    }
    e.preventDefault();

    function fallback() {
        if (copyWithTextarea(text)) {
            markCopied(button);
        } else {
            announce("data-copy-failed");
        }
    }

    const clipboard = window.navigator && window.navigator.clipboard;
    if (clipboard && clipboard.writeText) {
        clipboard.writeText(text).then(() => markCopied(button), fallback);
    } else {
        fallback();
    }
});

// --- Menus (top tabs, account button): native popovers, opened and closed by the browser. Added here: aria-expanded follows
// the menu, a menu is placed under its button, and Tab leaving an open menu closes it. ---
const pops = document.querySelectorAll(".k-pop[popover]");

function placePop(pop, button) {
    const r = button.getBoundingClientRect();
    const root = document.documentElement;
    const rtl = root.dir === "rtl";
    const width = root.clientWidth;
    const gap = 8;
    // Logical edges: screen start side to button start, button end to screen end side.
    const start = rtl ? width - r.right : r.left;
    const end = rtl ? r.left : width - r.right;
    pop.style.setProperty("--k-pop-top", (r.bottom + 4) + "px");
    if (pop.classList.contains("k-pop--acct")) {
        pop.style.setProperty("--k-pop-end", Math.max(gap, end) + "px");
        pop.style.removeProperty("--k-pop-start");
    } else {
        const own = pop.getBoundingClientRect().width;
        pop.style.setProperty("--k-pop-start", Math.max(gap, Math.min(start, width - gap - own)) + "px");
        pop.style.removeProperty("--k-pop-end");
    }
    pop.setAttribute("data-placed", "");
}

pops.forEach((pop) => {
    const button = document.querySelector("[popovertarget='" + pop.id + "']");
    if (!button) {
        return;
    }
    // The markup leaves aria-expanded out (a button without script keeps the state the browser gives it): say it from the real state.
    let isOpen = false;
    try {
        isOpen = pop.matches(":popover-open");
    } catch (e) { /* no popover support: closed */ }
    button.setAttribute("aria-expanded", isOpen ? "true" : "false");
    pop.addEventListener("toggle", (e) => {
        // The button says whether its menu is open, as a disclosure button does.
        button.setAttribute("aria-expanded", e.newState === "open" ? "true" : "false");
        // The toggle event comes a task after the menu opens, so until data-placed is back the menu may still sit at the CSS
        // fallback spot: the mark says "placed for this opening" and goes when the menu closes.
        if (e.newState === "open") {
            placePop(pop, button);
        } else {
            pop.removeAttribute("data-placed");
        }
    });
    pop.addEventListener("focusout", (e) => {
        const to = e.relatedTarget;
        if (to && to !== button && !pop.contains(to) && pop.matches(":popover-open")) {
            pop.hidePopover();
        }
    });
});

// --- Escape: one press backs out of one thing, the innermost. An open menu is closed by the browser itself (nothing else closes
// with it); then a confirm (details.k-confirm, delegated so swapped-in ones work): the one holding the focus, else the last one
// open. Focus goes back to the confirm's button. An Escape another script already used is left alone. ---
const popoverOpen = (pop) => {
    try {
        return pop.matches(":popover-open");
    } catch {
        return false;
    }
};

document.addEventListener("keydown", (e) => {
    if (e.key !== "Escape" || e.defaultPrevented) {
        return;
    }
    if (Array.prototype.some.call(pops, (pop) => popoverOpen(pop))) {
        return;
    }
    const open = Array.prototype.slice.call(document.querySelectorAll("details.k-confirm[open]"));
    const confirm = open.find((c) => c.contains(document.activeElement)) || open[open.length - 1];
    if (confirm) {
        const hadFocus = confirm.contains(document.activeElement);
        confirm.open = false;
        if (hadFocus) {
            confirm.querySelector("summary").focus();
        }
    }
});

// A fold opens when one of its fields fails validation.
document.addEventListener("invalid", (e) => {
    const fold = e.target && e.target.closest && e.target.closest("details.admin-fold, details.k-fold");
    if (fold && !fold.open) {
        fold.open = true;
    }
}, true);

// #fragment: open the folds around its target.
const openFolds = () => {
    const t = document.getElementById((window.location.hash + "").slice(1));
    let n = 0;
    for (let d = t && t.closest("details"); d; d = d.parentElement.closest("details")) n += !d.open && (d.open = true);
    if (n) t.scrollIntoView();
};
openFolds();
window.addEventListener("hashchange", openFolds);

// Back-forward cache: a restored page would come back with a menu still open.
window.addEventListener("pageshow", () => {
    pops.forEach((pop) => {
        try {
            if (pop.matches(":popover-open")) pop.hidePopover();
        } catch (e) { /* no popover support: nothing is open */ }
    });
});
