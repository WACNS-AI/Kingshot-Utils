// Reveal: numbers that count up and lines that draw themselves when they scroll into view. Two hooks, both opt-in in the markup:
//   data-reveal="count"  on a .k-stat__value, or on a wrapper around stats (each .k-stat__value inside is counted): counts from 0 to the plain number in its text (optional prefix/suffix such as "+",
//                        "K", "%"; not times, versions, negatives or ranks), once, when 30% visible, and ends on the exact text the
//                        server wrote (grouping, 12.5K, Arabic-Indic digits and all).
//   data-reveal="draw"   on a .k-spark or a chart svg: its [data-reveal-line] lines (and a sparkline's polyline) draw in by
//                        animating stroke-dashoffset (see 54-reveal.css).
// The page never shows a wrong number for longer than the count itself: what is on screen at load starts counting inside init (the
// module is deferred); what is below the fold is set to its zero form with the real value in a visually hidden sibling and data-reveal-final;
// and every way the page can leave the screen (print, hide, unload) or never lay the element out puts the real text back.
// Nothing happens under reduced motion, inside a table, or without IntersectionObserver: the server's markup is the page.
const MAX_MS = 600;
const SHOWN = 0.3;
const FALLBACK_MS = 10000;

const DIGIT = "0-9\\u0660-\\u0669\\u06F0-\\u06F9";
const NUMBER = new RegExp(`[${DIGIT}]+(?:[,.\\u066C\\u066B][${DIGIT}]+)*`);
const ANY_DIGIT = new RegExp(`[${DIGIT}]`);
const NOT_PLAIN = /[:\-\u2212#/]/;
const ZEROS = [0x30, 0x660, 0x6f0];

/** The count/draw time in ms: the --k-reveal-ms token the stylesheet also uses for the draw, never more than 600. */
export function duration() {
    let ms = MAX_MS;
    if (typeof getComputedStyle === "function" && typeof document !== "undefined" && document.documentElement) {
        const raw = String(getComputedStyle(document.documentElement).getPropertyValue("--k-reveal-ms") || "").trim();
        const v = parseFloat(raw);
        if (v > 0) {
            ms = /[^m]s$/.test(raw) ? v * 1000 : v;
        }
    }
    return Math.min(ms, MAX_MS);
}

function digitValue(ch) {
    const c = ch.charCodeAt(0);
    for (const z of ZEROS) {
        if (c >= z && c <= z + 9) {
            return c - z;
        }
    }
    return -1;
}

/**
 * Splits "+1,234.5K pts" into the text around its one number and what the number is (value, decimals, grouping, digit script).
 * Null when the text is not a plain number: none, several (1.5.2), a time (12:30), negative, a rank (#4) or a range.
 */
export function parse(text) {
    const m = NUMBER.exec(text);
    if (!m) {
        return null;
    }
    const token = m[0];
    const before = text.slice(0, m.index);
    const after = text.slice(m.index + token.length);
    if (ANY_DIGIT.test(before) || ANY_DIGIT.test(after) || NOT_PLAIN.test(before) || NOT_PLAIN.test(after)) {
        return null;
    }
    let zero = 0x30;
    for (const ch of token) {
        const d = digitValue(ch);
        if (d >= 0) {
            zero = ch.charCodeAt(0) - d;
            break;
        }
    }
    // "," and the Arabic thousands mark group; "." and the Arabic decimal mark start the fraction.
    const grouped = /[,\u066C]/.test(token);
    const parts = token.split(/[.\u066B]/);
    const fraction = parts.length > 1 ? parts[parts.length - 1] : "";
    if (parts.length > 2) {
        return null; // 1.5.2 is a version, not a number
    }
    const groups = parts[0].split(/[,٬]/);
    if (groups.length > 1 && (groups[0].length > 3 || groups.slice(1).some((g) => g.length !== 3))) {
        return null; // 1,5 or 12,34 is not grouping
    }
    const whole = (parts.length > 1 ? parts.slice(0, -1).join("") : parts[0]).replace(/[,\u066C]/g, "");
    const digits = (s) => Array.from(s, (ch) => digitValue(ch)).join("");
    const value = Number(digits(whole) + (fraction ? "." + digits(fraction) : ""));
    if (!Number.isFinite(value) || value === 0) {
        return null;
    }
    const sep = /\u066C/.test(token) ? "\u066C" : ",";
    const dot = /\u066B/.test(token) ? "\u066B" : ".";
    return { before, after, value, decimals: fraction.length, grouped, zero, sep, dot };
}

/** The number at `value` in the same style as the parsed one (same decimals, grouping and digit script). */
export function format(p, value) {
    let s = value.toFixed(p.decimals);
    let [whole, fraction] = s.split(".");
    if (p.grouped) {
        whole = whole.replace(/\B(?=(\d{3})+(?!\d))/g, p.sep);
    }
    s = fraction === undefined ? whole : whole + p.dot + fraction;
    if (p.zero !== 0x30) {
        s = s.replace(/\d/g, (d) => String.fromCharCode(p.zero + Number(d)));
    }
    return p.before + s + p.after;
}

const ease = (t) => 1 - Math.pow(1 - t, 3);
const items = [];

function shown(el) {
    const r = el.getBoundingClientRect();
    if (!(r.height > 0)) {
        return false;
    }
    const h = window.innerHeight || document.documentElement.clientHeight || 0;
    const seen = Math.min(r.bottom, h) - Math.max(r.top, 0);
    return seen >= r.height * SHOWN || seen >= h * SHOWN;
}

// Puts the server's own markup back and stops whatever was running.
function finish(it) {
    if (it.state === "done") {
        return;
    }
    it.state = "done";
    if (it.kind === "count") {
        it.node.textContent = it.finalText;
        it.el.removeAttribute("data-reveal-final");
        it.node.removeAttribute("aria-hidden");
        if (it.sr) {
            it.sr.remove();
            it.sr = null;
        }
    } else {
        it.lines.forEach((l) => l.removeAttribute("pathLength"));
        it.el.removeAttribute("data-reveal-state");
    }
}

function startCount(it) {
    it.state = "running";
    const ms = duration();
    const start = performance.now();
    it.node.textContent = format(it.p, 0);
    const step = (now) => {
        if (it.state !== "running") {
            return;
        }
        const t = Math.min(1, (now - start) / ms);
        if (t >= 1) {
            finish(it);
        } else {
            it.node.textContent = format(it.p, it.p.value * ease(t));
            requestAnimationFrame(step);
        }
    };
    requestAnimationFrame(step);
}

function startDraw(it) {
    it.state = "running";
    it.el.setAttribute("data-reveal-state", "running");
    // Afterwards the lines go back to what the page styled them as (a dashed series must stay dashed).
    setTimeout(() => finish(it), duration() + 100);
}

function start(it) {
    if (it.state === "armed") {
        (it.kind === "count" ? startCount : startDraw)(it);
    }
}

function reduced() {
    return typeof matchMedia === "function" && matchMedia("(prefers-reduced-motion: reduce)").matches;
}

const LINES = "[data-reveal-line], .k-spark polyline";

// The item for one element that is itself the thing to animate (a stat value, or a svg with lines), or null.
function itemFor(el, kind) {
    if (el.closest("table") || el.hasAttribute("data-reveal-bound")) {
        return null;
    }
    if (kind === "count") {
        // K/_Stat keeps the number in a <span dir="ltr"> directly inside the value; any other element is written to directly.
        const node = el.querySelector(":scope > span[dir]") || el;
        const finalText = node.textContent;
        const p = parse(finalText);
        return p ? { kind, el, node, p, finalText, state: "idle" } : null;
    }
    const lines = Array.from(el.querySelectorAll(LINES));
    if (el.matches && el.matches("[data-reveal-line]")) {
        lines.push(el);
    }
    return lines.length ? { kind, el, lines, state: "idle" } : null;
}

// data-reveal sits either on the stat value / chart itself or on a wrapper around stats, in which case every .k-stat__value inside is counted.
function prepare(el) {
    const kind = el.getAttribute("data-reveal");
    if (kind !== "count" && kind !== "draw") {
        return [];
    }
    if (kind === "count" && !(el.matches && el.matches(".k-stat__value"))) {
        const values = Array.from(el.querySelectorAll(".k-stat__value"));
        if (values.length > 0) {
            return values.map((v) => itemFor(v, kind)).filter(Boolean);
        }
    }
    const it = itemFor(el, kind);
    return it ? [it] : [];
}

export function init(root = document) {
    if (reduced() || typeof IntersectionObserver !== "function") {
        return;
    }
    const fresh = [];
    root.querySelectorAll("[data-reveal]").forEach((el) => {
        for (const it of prepare(el)) {
            it.el.setAttribute("data-reveal-bound", "");
            fresh.push(it);
        }
    });
    if (fresh.length === 0) {
        return;
    }
    const byEl = new Map();
    const io = new IntersectionObserver(
        (entries) => {
            for (const e of entries) {
                const it = byEl.get(e.target);
                // A tall chart counts as seen once a third of the screen is on it, not only when 30% of itself is.
                const h = window.innerHeight || 0;
                if (it && e.isIntersecting && (e.intersectionRatio >= SHOWN || (e.intersectionRect && e.intersectionRect.height >= h * SHOWN))) {
                    io.unobserve(e.target);
                    start(it);
                }
            }
        },
        { threshold: [0, 0.1, SHOWN] },
    );
    for (const it of fresh) {
        items.push(it);
        byEl.set(it.el, it);
        it.state = "armed";
        if (it.kind === "draw") {
            it.lines.forEach((l) => l.setAttribute("pathLength", "1"));
            it.el.setAttribute("data-reveal-state", "armed");
        }
        if (it.kind === "count") {
            // A plain span's aria-label is ignored by screen readers, so the real value sits in a visually hidden sibling while the
            // animated number is hidden from them; finish() removes both.
            const sr = document.createElement("span");
            sr.className = "k-stat__sr";
            sr.textContent = it.finalText;
            it.node.setAttribute("aria-hidden", "true");
            it.node.after(sr);
            it.sr = sr;
        }
        if (shown(it.el)) {
            // On screen at load: no moment of the wrong number, it starts inside init.
            start(it);
        } else {
            if (it.kind === "count") {
                it.el.setAttribute("data-reveal-final", it.finalText);
                it.node.textContent = format(it.p, 0);
            }
            io.observe(it.el);
        }
    }
    const restore = () => items.forEach((it) => finish(it));
    addEventListener("beforeprint", restore);
    addEventListener("pagehide", restore);
    document.addEventListener("visibilitychange", () => {
        if (document.hidden) {
            restore();
        }
    });
    // Anything never laid out (display:none, a closed fold) cannot be seen to intersect: show it as the server wrote it.
    setTimeout(() => items.forEach((it) => it.state === "armed" && !(it.el.getBoundingClientRect().height > 0) && finish(it)), FALLBACK_MS);
}

if (typeof document !== "undefined") {
    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", () => init());
    } else {
        init();
    }
}
