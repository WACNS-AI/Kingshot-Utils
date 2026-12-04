// Sortable tables: <table data-sortable>, th[data-sort="num|text"] holding a <button>.
// Cells sort by data-value when present (raw numbers), else by text. Empty values stay last.
// Numbers sort high to low first unless the header says data-sort-first="ascending" (ranks).
const lang = document.documentElement.lang || undefined;

function sortValue(cell) {
    if (!cell) {
        return "";
    }
    const v = cell.getAttribute("data-value");
    return (v === null ? cell.textContent : v).trim();
}

function sortables(root) {
    root.querySelectorAll("table[data-sortable]").forEach((table) => {
        const body = table.tBodies[0];
        if (!body || table.hasAttribute("data-ks-sort-wired")) {
            return; // nothing to sort, or already wired (a swap announced it again, or this file ran twice)
        }
        table.setAttribute("data-ks-sort-wired", "");
        const headers = table.querySelectorAll("thead th[data-sort]");
        const collator = new Intl.Collator(lang, { numeric: true, sensitivity: "base" });

        headers.forEach((th) => {
            const button = th.querySelector("button");
            if (!button) {
                return;
            }
            button.addEventListener("click", () => {
                const index = th.cellIndex;
                const numeric = th.getAttribute("data-sort") === "num";
                const current = th.getAttribute("aria-sort");
                const first = th.getAttribute("data-sort-first") || (numeric ? "descending" : "ascending");
                const dir = current === "ascending" ? "descending"
                    : current === "descending" ? "ascending"
                    : first;

                headers.forEach((h) => h.setAttribute("aria-sort", "none"));
                th.setAttribute("aria-sort", dir);

                const rows = Array.prototype.slice.call(body.rows);
                rows.sort((a, b) => {
                    const va = sortValue(a.cells[index]);
                    const vb = sortValue(b.cells[index]);
                    if (va === "" || vb === "") {
                        return (va === "") - (vb === "");
                    }
                    const c = numeric ? Number(va) - Number(vb) : collator.compare(va, vb);
                    return dir === "ascending" ? c : -c;
                });
                rows.forEach((row) => body.appendChild(row));
                syncProxies(table);
            });
        });
    });
}

// Sort buttons outside a table: button[data-sort-proxy="<column index>"][aria-controls="<table id>"].
// They press the column's own header button, for columns hidden on narrow screens.
function headerCell(table, proxy) {
    const head = table && table.tHead && table.tHead.rows[0];
    return head ? head.cells[parseInt(proxy.getAttribute("data-sort-proxy"), 10)] : null;
}

function syncProxies(table) {
    if (!table.id) {
        return;
    }
    document.querySelectorAll('button[data-sort-proxy][aria-controls="' + table.id + '"]').forEach((proxy) => {
        const th = headerCell(table, proxy);
        const dir = th ? th.getAttribute("aria-sort") || "none" : "none";
        proxy.setAttribute("aria-pressed", dir === "none" ? "false" : "true");
        proxy.setAttribute("data-dir", dir);
    });
}

function sortProxies(root) {
    root.querySelectorAll("button[data-sort-proxy][aria-controls]").forEach((proxy) => {
        if (proxy.hasAttribute("data-ks-sort-wired")) {
            return;
        }
        proxy.setAttribute("data-ks-sort-wired", "");
        proxy.addEventListener("click", () => {
            const th = headerCell(document.getElementById(proxy.getAttribute("aria-controls")), proxy);
            const button = th && th.querySelector("button");
            if (button) {
                button.click();
            }
        });
    });
}

function enhance(root) {
    sortables(root);
    sortProxies(root);
}

enhance(document);
// Tables in content swapped in by a refresh or the fetching poller.
document.addEventListener("ks:swapped", (e) => enhance(e.detail));
