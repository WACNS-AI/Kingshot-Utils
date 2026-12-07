// "Find a page" in the admin menu. Filters the menu's links by their label (data-find, lower-cased in the page's language);
// Enter opens the first match. No server call: the labels are already in the page.
function wire(box) {
    const nav = box.closest("nav");
    const input = box.querySelector("[data-admin-find]");
    const status = box.querySelector("[data-admin-find-status]");
    if (!nav || !input) {
        return;
    }
    const links = Array.from(nav.querySelectorAll("a[data-find]"));
    const cats = Array.from(nav.querySelectorAll("details.k-adm-cat"));
    const opened = new Map(cats.map((c) => [c, c.open]));

    function matches() {
        const q = input.value.trim().toLowerCase();
        return q === "" ? null : links.filter((a) => a.dataset.find.includes(q));
    }

    function apply() {
        const hits = matches();
        links.forEach((a) => {
            const li = a.closest("li");
            if (li) {
                li.hidden = hits !== null && !hits.includes(a);
            }
        });
        cats.forEach((c) => {
            if (hits === null) {
                c.hidden = false;
                c.open = opened.get(c);
            } else {
                const any = Array.from(c.querySelectorAll("a[data-find]")).some((a) => hits.includes(a));
                c.hidden = !any;
                c.open = any;
            }
        });
        if (!status) {
            return;
        }
        status.textContent = hits === null ? "" : hits.length === 0 ? status.dataset.none : status.dataset.count.replace("{0}", String(hits.length));
    }

    input.addEventListener("input", apply);
    input.addEventListener("keydown", (e) => {
        if (e.key === "Enter") {
            const hits = matches();
            e.preventDefault();
            if (hits && hits.length > 0) {
                window.location.assign(hits[0].href);
            }
        }
    });
}

document.querySelectorAll("[data-admin-find-box]").forEach(wire);
