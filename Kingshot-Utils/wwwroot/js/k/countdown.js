// Countdowns: <time data-k-countdown datetime="..."> from K/_Countdown. The server wrote the value it had as text in each tile
// ([data-k-cd-val] = d, h, m, s); this keeps them current: every minute, or every second when the tiles show seconds. The text of a
// tile becomes one cell per digit, and only a digit that changed rolls (the old and new digit are stacked and the strip slides up by
// one with transform: translateY, see 50-countdown.css). With reduced motion, or in a hidden tab, the digit is swapped with no roll.
// The ticking digits are never announced (the tiles are aria-hidden, the time is aria-live="off"): the polite line [data-k-cd-sr]
// is rewritten when a minute changes. Reaching zero reloads the page once so the server can show what comes next.
const SELECTOR = "time[data-k-countdown][datetime]";
const REDUCED = "(prefers-reduced-motion: reduce)";
const states = new WeakMap();
let timer = 0;

const pad = (n) => (n < 10 ? "0" : "") + n;

function reducedMotion() {
    try {
        return !!(window.matchMedia && window.matchMedia(REDUCED).matches);
    } catch {
        return false;
    }
}

function el(tag, className) {
    const node = document.createElement(tag);
    if (className) {
        node.className = className;
    }
    return node;
}

// One cell per character: <span class="k-cd__d"><span class="k-cd__s"><i>7</i></span></span>
function build(tile, text) {
    tile.val.textContent = "";
    tile.cells = [];
    for (const ch of text) {
        const cell = el("span", "k-cd__d");
        const strip = el("span", "k-cd__s");
        const face = el("i");
        face.textContent = ch;
        strip.appendChild(face);
        cell.appendChild(strip);
        tile.val.appendChild(cell);
        tile.cells.push({ strip, face, done: null });
    }
    tile.text = text;
}

function swap(cell, ch) {
    if (cell.done) {
        cell.done();
    }
    cell.face.textContent = ch;
}

function roll(cell, ch) {
    if (cell.done) {
        cell.done();
    }
    const next = el("i");
    next.textContent = ch;
    cell.strip.appendChild(next);
    cell.strip.setAttribute("data-roll", "");
    const old = cell.face;
    let finished = false;
    const done = () => {
        if (finished) {
            return;
        }
        finished = true;
        cell.done = null;
        cell.strip.removeChild(old);
        cell.strip.removeAttribute("data-roll");
        cell.face = next;
    };
    cell.done = done;
    cell.strip.addEventListener("animationend", done, { once: true });
    setTimeout(done, 500); // an animation that never runs (hidden, display: none) still ends
}

function setup(time) {
    const tiles = [];
    time.querySelectorAll("[data-k-cd-val]").forEach((val) => {
        const tile = { key: val.getAttribute("data-k-cd-val"), val, text: "", cells: [] };
        build(tile, val.textContent.trim());
        tiles.push(tile);
    });
    const names = [];
    time.querySelectorAll("[data-k-cd-unit]").forEach((n) => names.push(n.textContent.trim()));
    const until = Date.parse(time.getAttribute("datetime"));
    const state = {
        tiles,
        names,
        sr: time.querySelector("[data-k-cd-sr]"),
        label: time.getAttribute("data-label") || "",
        sep: time.getAttribute("data-sep") || ", ",
        until,
        armed: until - Date.now() > 0, // only a countdown that was still running when it loaded reloads at zero
    };
    states.set(time, state);
    return state;
}

function update(time) {
    const state = states.get(time) || setup(time);
    const until = Date.parse(time.getAttribute("datetime"));
    if (isNaN(until)) {
        return state;
    }
    state.until = until;
    const left = Math.max(0, Math.floor((until - Date.now()) / 1000));
    const values = { d: Math.floor(left / 86400), h: Math.floor(left / 3600) % 24, m: Math.floor(left / 60) % 60, s: left % 60 };
    const still = reducedMotion() || document.hidden;
    const spoken = [];
    state.tiles.forEach((tile, i) => {
        const value = values[tile.key];
        const text = pad(value);
        if (text !== tile.text) {
            if (text.length !== tile.text.length) {
                build(tile, text);
            } else {
                for (let c = 0; c < text.length; c++) {
                    if (text[c] !== tile.text[c]) {
                        (still ? swap : roll)(tile.cells[c], text[c]);
                    }
                }
                tile.text = text;
            }
        }
        if (tile.key !== "s") {
            spoken.push((state.names[i] || "") + " " + value);
        }
    });
    if (state.sr) {
        const line = state.label + ": " + spoken.join(state.sep);
        if (state.sr.textContent !== line) {
            state.sr.textContent = line;
        }
    }
    if (left <= 0 && state.armed) {
        state.armed = false;
        reloadOnce(time.getAttribute("datetime"));
    }
    return state;
}

// Once per page and target: if the server still shows this countdown running after the reload, the page does not loop.
function reloadOnce(target) {
    const key = "k-cd-reload:" + window.location.pathname + window.location.search + "|" + target;
    try {
        if (window.sessionStorage.getItem(key)) {
            return;
        }
        window.sessionStorage.setItem(key, "1");
    } catch {
        return; // no storage, no safe way to know it already reloaded
    }
    window.location.reload();
}

function tick() {
    // Looked up on every tick so a countdown swapped in by an in-place refresh is picked up too.
    const now = Date.now();
    let next = 60000;
    document.querySelectorAll(SELECTOR).forEach((time) => {
        const state = update(time);
        const left = state.until - now;
        if (left > 0) {
            const unit = state.tiles.some((t) => t.key === "s") ? 1000 : 60000;
            next = Math.min(next, (left % unit) + 5); // just after the displayed value changes
        }
    });
    clearTimeout(timer);
    timer = setTimeout(tick, Math.max(next, 5));
}

document.addEventListener("visibilitychange", () => {
    if (!document.hidden) {
        tick();
    }
});
window.addEventListener("pageshow", tick);
tick();
