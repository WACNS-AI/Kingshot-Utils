// Reveal: numbers that count up and lines that draw themselves when they scroll into view. Two hooks, both opt-in in the markup:
//   data-reveal="count"  on a .k-stat__value: counts from 0 to the number already in its text, once, when 30% visible, in at most
//                        600 ms, and ends on the exact text the server wrote (grouping, 12.5K, Arabic-Indic digits and all).
//   data-reveal="draw"   on a .k-spark or a chart svg: its unfilled lines draw in by animating stroke-dashoffset (see 54-reveal.css).
// Nothing happens under reduced motion, inside a table, or without IntersectionObserver: the server's markup is the page.
export const DURATION_MS = 600;
const THRESHOLD = 0.3;

const DIGIT = "0-9\u0660-\u0669\u06F0-\u06F9";
const NUMBER = new RegExp(`[${DIGIT}]+(?:[,.\u066C\u066B][${DIGIT}]+)*`);
const ZEROS = [0x30, 0x660, 0x6f0];

function digitValue(ch) {
    const c = ch.charCodeAt(0);
    for (const z of ZEROS) {
        if (c >= z && c <= z + 9) {
            return c - z;
        }
    }
    return -1;
}

/** Splits "+1,234.5K pts" into the text around the first number and what the number is (its value, decimals, grouping, digit script); null when there is none. */
export function parse(text) {
    const m = NUMBER.exec(text);
    if (!m) {
        return null;
    }
    const token = m[0];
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
    const whole = (parts.length > 1 ? parts.slice(0, -1).join("") : parts[0]).replace(/[,\u066C]/g, "");
    const digits = (s) => Array.from(s, (ch) => digitValue(ch)).join("");
    const value = Number(digits(whole) + (fraction ? "." + digits(fraction) : ""));
    if (!Number.isFinite(value)) {
        return null;
    }
    const sep = /\u066C/.test(token) ? "\u066C" : ",";
    const dot = /\u066B/.test(token) ? "\u066B" : ".";
    return { before: text.slice(0, m.index), after: text.slice(m.index + token.length), value, decimals: fraction.length, grouped, zero, sep, dot };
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

function count(el) {
    // K/_Stat keeps the value in an inner <span dir="ltr">; any other element is written to directly.
    const node = el.querySelector("[dir]") || el;
    const finalText = node.textContent;
    const p = parse(finalText);
    if (!p || p.value === 0) {
        return;
    }
    const start = performance.now();
    const step = (now) => {
        const t = Math.min(1, (now - start) / DURATION_MS);
        node.textContent = t >= 1 ? finalText : format(p, p.value * ease(t));
        if (t < 1) {
            requestAnimationFrame(step);
        }
    };
    node.textContent = format(p, 0);
    requestAnimationFrame(step);
}

const LINES = 'polyline[fill="none"], path[fill="none"], [data-reveal-line]';

function arm(el) {
    const lines = el.querySelectorAll(LINES);
    if (lines.length === 0) {
        return false;
    }
    // pathLength=1 makes the dash arrays unit-free, so it works for any line length and with non-scaling strokes.
    lines.forEach((l) => l.setAttribute("pathLength", "1"));
    el.setAttribute("data-reveal-state", "armed");
    return true;
}

function draw(el) {
    el.setAttribute("data-reveal-state", "running");
}

function reduced() {
    return typeof matchMedia === "function" && matchMedia("(prefers-reduced-motion: reduce)").matches;
}

export function init(root = document) {
    if (reduced() || typeof IntersectionObserver !== "function") {
        return;
    }
    const targets = [];
    root.querySelectorAll("[data-reveal]").forEach((el) => {
        const kind = el.getAttribute("data-reveal");
        if ((kind !== "count" && kind !== "draw") || el.closest("table") || el.hasAttribute("data-reveal-done")) {
            return;
        }
        if (kind === "draw" && !arm(el)) {
            return;
        }
        targets.push(el);
    });
    if (targets.length === 0) {
        return;
    }
    const io = new IntersectionObserver(
        (entries) => {
            for (const e of entries) {
                if (!e.isIntersecting || e.target.hasAttribute("data-reveal-done")) {
                    continue;
                }
                e.target.setAttribute("data-reveal-done", "");
                io.unobserve(e.target);
                if (e.target.getAttribute("data-reveal") === "count") {
                    count(e.target);
                } else {
                    draw(e.target);
                }
            }
        },
        { threshold: THRESHOLD },
    );
    targets.forEach((el) => io.observe(el));
}

if (typeof document !== "undefined") {
    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", () => init());
    } else {
        init();
    }
}
