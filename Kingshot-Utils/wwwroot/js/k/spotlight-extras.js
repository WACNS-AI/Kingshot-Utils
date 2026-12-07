// What the spotlight (spotlight.js) adds beyond a quick jump, loaded the first time the dialog opens so the script every page carries stays small:
//  - the visitor's recent searches when the field is empty (the server's list for a signed-in visitor; the browser's own, kc.recents.v1, for a
//    signed-out one, sent as references that the server labels and checks against the removal list), with remove and clear;
//  - remembering what a visitor opens (a POST for a signed-in visitor; the browser's list otherwise);
//  - three loading rows after search.skeleton_delay_ms, the "Search is having trouble" line with Retry, "See all results" following the text;
//  - Home, End, and Delete (or Backspace in an empty field) on a highlighted recent;
//  - the back gesture on a phone closes the dialog (a history entry is pushed while it is open).
export default function (ctx) {
    const { dialog, form, input, results, list, hooks } = ctx;
    const mode = form.getAttribute("data-recents") || "off";
    const max = Math.max(0, Number(form.getAttribute("data-recents-max")) || 0);
    const url = form.getAttribute("data-recents-url");
    const wait = Math.max(0, Number(form.getAttribute("data-skeleton")) || 200);
    const skeleton = dialog.querySelector("[data-spot-skeleton]");
    const errorLine = dialog.querySelector("[data-spot-error]");
    const seeAll = dialog.querySelector("[data-spot-all]");
    const post = dialog.querySelector("[data-spot-recent]");
    const key = "kc.recents.v1";
    let skeletonTimer = 0;
    let pushed = false;

    const stored = () => {
        try {
            const items = JSON.parse(localStorage.getItem(key) || "[]");
            return Array.isArray(items) ? items.filter((x) => x && typeof x.k === "string" && typeof x.r === "string") : [];
        } catch (e) {
            return [];
        }
    };
    const save = (items) => {
        try {
            localStorage.setItem(key, JSON.stringify(items.slice(0, max)));
        } catch (e) {
            // A full or blocked store: no recents for this visitor, never an error.
        }
    };
    const send = (path, kind, ref) => {
        const data = new FormData(post);
        if (kind) {
            data.set("kind", kind);
            data.set("ref_key", ref);
        }
        fetch(post.getAttribute("action") + path, { method: "POST", body: data, credentials: "same-origin", keepalive: true, headers: { "X-Requested-With": "fetch" } }).catch(() => {});
    };

    // Loading rows and the error line.
    hooks.busy = (on) => {
        clearTimeout(skeletonTimer);
        results.setAttribute("aria-busy", on ? "true" : "false");
        if (skeleton) {
            skeleton.hidden = true;
            if (on) {
                skeletonTimer = setTimeout(() => (skeleton.hidden = false), wait);
            }
        }
        if (errorLine && on) {
            errorLine.hidden = true;
        }
    };
    hooks.failed = () => {
        ctx.show("", 0, "", "");
        ctx.hint.hidden = true;
        if (errorLine) {
            errorLine.hidden = false;
        }
    };

    // Recents on an empty field.
    async function recents() {
        if (mode === "off" || !url || input.value.trim()) {
            return;
        }
        const mine = stored();
        if (mode === "local" && mine.length === 0) {
            return;
        }
        ctx.abort();
        const seq = ctx.bump();
        try {
            const res = await fetch(url + (mine.length && mode === "local" ? "?r=" + encodeURIComponent(mine.map((x) => x.k + ":" + x.r).join(",")) : ""), {
                headers: { "X-Requested-With": "fetch" },
                credentials: "same-origin"
            });
            const body = await res.text();
            if (seq !== ctx.current() || !res.ok || input.value.trim()) {
                return;
            }
            const holder = document.createElement("template");
            holder.innerHTML = body;
            const fragment = holder.content.querySelector("[data-spot-fragment]");
            const count = fragment ? Number(fragment.getAttribute("data-spot-count")) || 0 : 0;
            if (fragment && mode === "local") {
                const keep = (fragment.getAttribute("data-recent-refs") || "").split(",");
                save(mine.filter((x) => keep.includes(x.k + ":" + x.r))); // forget what the server dropped
            }
            if (count > 0) {
                ctx.show(fragment.innerHTML, count, "", "");
            }
        } catch (e) {
            // Recents are a convenience: a failure leaves the idle hint.
        }
    }
    hooks.idle = recents;

    hooks.remember = (option) => {
        const kind = option.getAttribute("data-recent-kind");
        const ref = option.getAttribute("data-recent-ref");
        if (!kind || !ref || mode === "off") {
            return;
        }
        if (mode === "local") {
            save([{ k: kind, r: ref }, ...stored().filter((x) => !(x.k === kind && x.r === ref))]);
        } else if (post) {
            send("", kind, ref);
        }
    };

    const forget = (kind, ref) => {
        if (mode === "local") {
            save(stored().filter((x) => !(x.k === kind && x.r === ref)));
        } else if (post) {
            send("/remove", kind, ref);
        }
    };

    dialog.addEventListener("click", (e) => {
        const t = e.target && e.target.closest ? e.target : null;
        const x = t && t.closest("[data-recent-remove]");
        if (x) {
            e.preventDefault();
            forget(x.getAttribute("data-recent-kind"), x.getAttribute("data-recent-ref"));
            (x.closest(".k-spot-recent") || x).remove();
        } else if (t && t.closest("[data-recent-clear]")) {
            e.preventDefault();
            if (mode === "local") {
                save([]);
            } else if (post) {
                send("/clear");
            }
            ctx.show("", 0, ctx.idleHint, "");
        } else if (t && t.closest("[data-spot-retry]")) {
            e.preventDefault();
            ctx.search();
        }
    });

    input.addEventListener("keydown", (e) => {
        if (e.isComposing) {
            return;
        }
        const options = ctx.options();
        const current = ctx.active();
        if ((e.key === "Home" || e.key === "End") && current && options.length) {
            e.preventDefault();
            ctx.setActive(e.key === "Home" ? options[0] : options[options.length - 1]);
        } else if ((e.key === "Delete" || (e.key === "Backspace" && !input.value)) && current && current.hasAttribute("data-recent-item")) {
            e.preventDefault();
            forget(current.getAttribute("data-recent-kind"), current.getAttribute("data-recent-ref"));
            (current.closest(".k-spot-recent") || current).remove();
            ctx.setActive(null);
        }
    });

    // "See all results and filters" follows the text.
    if (seeAll) {
        const base = seeAll.getAttribute("href");
        input.addEventListener("input", () => {
            const text = input.value.trim();
            seeAll.setAttribute("href", base + (text ? "?q=" + encodeURIComponent(text) : ""));
        });
    }

    // The back gesture closes the dialog (a phone has no Escape). Closing by the button or Escape takes the pushed entry back off
    // with history.back(), which lands later as a popstate of its own: that one must not close a dialog reopened meanwhile (Ctrl+K
    // right after Escape), and the reopened dialog pushes its entry only once that back has landed.
    let backPending = false;
    let pushAfterBack = false;
    const push = () => {
        try {
            history.pushState({ kSpotlight: true }, "");
            pushed = true;
        } catch (e) {
            pushed = false;
        }
    };
    const opened = () => {
        if (backPending) {
            pushAfterBack = true;
        } else {
            push();
        }
    };
    window.addEventListener("popstate", () => {
        if (backPending) {
            backPending = false;
            if (pushAfterBack && dialog.open) {
                pushAfterBack = false;
                push();
            }
            return;
        }
        if (dialog.open) {
            pushed = false;
            dialog.close();
        }
    });
    dialog.addEventListener("close", () => {
        hooks.busy(false);
        pushAfterBack = false;
        if (pushed) {
            pushed = false;
            backPending = true;
            history.back(); // closed by the button or Escape: take the entry the open pushed back off
        }
    });
    hooks.opened = () => {
        opened();
        recents();
    };

    // The extras load after the dialog first opened: do what open() could not.
    if (dialog.open) {
        hooks.opened();
    }
}
