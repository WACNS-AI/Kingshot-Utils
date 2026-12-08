// The Intel page (/intel, Features/Search/Views/Intel/Index.cshtml). The page works without this script (a plain GET form and links); this adds:
//  - "/" focuses the search field when no field has the focus and the page has no spotlight (the spotlight owns "/"), and the field is focused on load only on a device with a hover pointer
//    (no keyboard pop-up on a phone);
//  - the type chips submit the form when one is chosen;
//  - the recent searches of a signed-out visitor, kept in the browser (localStorage "kc.recents.v1", never sent except as references to be
//    labelled and checked against the removal list), and remembering what a visitor opens (the server's list for a signed-in one).
const form = document.querySelector("[data-intel-form]");
const input = form && form.querySelector("[data-intel-input]");
const storeKey = "kc.recents.v1";

function inField(el) {
    return !!el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));
}

if (form && input) {
    if (window.matchMedia && window.matchMedia("(hover: hover)").matches && !input.value) {
        input.focus();
    }

    document.addEventListener("keydown", (e) => {
        // "/" belongs to the spotlight wherever it exists; this is the fallback for a page without one. Which script registers its
        // listener first is not fixed, so the test is on the spotlight's presence, not on whether it already handled the key.
        const dialog = document.getElementById("k-spotlight");
        if (e.defaultPrevented || (dialog && typeof dialog.showModal === "function")) {
            return;
        }
        if (e.key === "/" && !e.ctrlKey && !e.metaKey && !e.altKey && !e.isComposing && !inField(document.activeElement)) {
            e.preventDefault();
            input.focus();
            input.select();
        }
    });

    form.addEventListener("change", (e) => {
        if (e.target && e.target.matches && e.target.matches("[data-intel-type]")) {
            form.requestSubmit();
        }
    });
}

function stored() {
    try {
        const list = JSON.parse(localStorage.getItem(storeKey) || "[]");
        return Array.isArray(list) ? list.filter((x) => x && typeof x.k === "string" && typeof x.r === "string") : [];
    } catch (e) {
        return [];
    }
}

const host = document.querySelector("[data-intel-recents]");
const max = Math.max(0, Number((host && host.getAttribute("data-recents-max")) || 0));

function save(list) {
    try {
        localStorage.setItem(storeKey, JSON.stringify(list.slice(0, max || 10)));
    } catch (e) {
        // A full or blocked store: no recents, never an error.
    }
}

// A signed-out visitor's list: ask the server to label and check the references, then draw the list it returns.
async function load() {
    const list = stored();
    if (!host || list.length === 0) {
        return;
    }
    try {
        const res = await fetch(host.getAttribute("data-recents-url") + "?view=list&r=" + encodeURIComponent(list.map((x) => x.k + ":" + x.r).join(",")), {
            headers: { "X-Requested-With": "fetch" },
            credentials: "same-origin"
        });
        if (!res.ok) {
            return;
        }
        host.innerHTML = await res.text();
        // Forget what the server dropped (a player who asked to be removed).
        const kept = Array.from(host.querySelectorAll("[data-recent-kind][data-recent-ref]")).map((a) => a.getAttribute("data-recent-kind") + ":" + a.getAttribute("data-recent-ref"));
        save(list.filter((x) => kept.includes(x.k + ":" + x.r)));
    } catch (e) {
        // Recents are a convenience.
    }
}

if (host) {
    load();
    host.addEventListener("click", (e) => {
        const target = e.target;
        const x = target && target.closest && target.closest("[data-recent-remove]");
        if (x) {
            e.preventDefault();
            save(stored().filter((s) => !(s.k === x.getAttribute("data-recent-kind") && s.r === x.getAttribute("data-recent-ref"))));
            const item = x.closest("li");
            if (item) {
                item.remove();
            }
        } else if (target && target.closest && target.closest("[data-recent-clear]")) {
            e.preventDefault();
            save([]);
            host.innerHTML = "";
        }
    });
}

// Opening a result remembers it. The kind and reference are read from the address the link goes to.
function refOf(href) {
    let path;
    try {
        path = new URL(href, window.location.origin).pathname;
    } catch (e) {
        return null;
    }
    let m = /^\/players\/(\d{5,12})$/.exec(path);
    if (m) {
        return { k: "player", r: m[1] };
    }
    m = /^\/alliances\/(\d{1,6})\/([^/]+)$/.exec(path);
    if (m) {
        return { k: "alliance", r: m[1] + "/" + decodeURIComponent(m[2]) };
    }
    m = /^\/kingdoms\/(\d{1,6})$/.exec(path);
    return m ? { k: "kingdom", r: m[1] } : null;
}

const results = document.querySelector("[data-search-results]");
const recentForm = document.querySelector("[data-intel-recent]");
if (results) {
    results.addEventListener("click", (e) => {
        const link = e.target && e.target.closest && e.target.closest("a[href]");
        const ref = link && !link.closest("[data-intel-recents], [data-intel-recents-list]") ? refOf(link.getAttribute("href")) : null;
        if (!ref) {
            return;
        }
        if (recentForm) {
            const data = new FormData(recentForm);
            data.set("kind", ref.k);
            data.set("ref_key", ref.r);
            fetch(recentForm.getAttribute("action"), { method: "POST", body: data, credentials: "same-origin", keepalive: true, headers: { "X-Requested-With": "fetch" } }).catch(() => {});
        } else if (host || document.querySelector('[data-recents="local"]')) {
            const next = stored().filter((s) => !(s.k === ref.k && s.r === ref.r));
            next.unshift(ref);
            save(next);
        }
    });
}
