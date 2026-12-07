// The sign-up hour grid. The server draws it in the member's zone (or UTC when signed out); here it is redrawn in the browser's
// zone: 24 cells from the browser's local midnight of the event's date, in blocks, each cell setting the UTC hour that contains
// its start (the form still posts UTC hours). Quick-pick chips set the cells whose local hour they name.
(function (root) {
    "use strict";

    function pad(n) { return (n < 10 ? "0" : "") + n; }

    // "20", or "20:30" in a zone with a half-hour offset.
    function clock(d) { return d.getMinutes() ? pad(d.getHours()) + ":" + pad(d.getMinutes()) : pad(d.getHours()); }

    function iso(d) { return d.toISOString().replace(/\.\d+Z$/, "Z"); }

    // The cells of the event's local day in the browser's zone.
    function cellsFor(startIso, tzOffsetOverride) {
        var start = new Date(startIso);
        var midnight = new Date(start.getFullYear(), start.getMonth(), start.getDate());
        var cells = [];
        for (var k = 0; k < 24; k++) {
            var at = new Date(midnight.getTime() + k * 3600000);
            cells.push({
                utcHour: at.getUTCHours(),
                local: clock(at),
                localHour: at.getHours(),
                utc: pad(at.getUTCHours()) + "Z",
                iso: iso(at),
                at: at
            });
        }
        return cells;
    }

    function blocksOf(cells, group) {
        if (!(group > 0) || 24 % group !== 0) group = 4;
        var blocks = [];
        for (var i = 0; i < cells.length; i += group) {
            var part = cells.slice(i, i + group);
            var end = new Date(part[part.length - 1].at.getTime() + 3600000);
            blocks.push({ label: clock(part[0].at) + "-" + clock(end), cells: part });
        }
        return blocks;
    }

    function el(doc, tag, cls, attrs) {
        var e = doc.createElement(tag);
        if (cls) e.className = cls;
        for (var k in attrs || {}) e.setAttribute(k, attrs[k]);
        return e;
    }

    function redraw(grid) {
        var doc = grid.ownerDocument;
        var start = grid.getAttribute("data-start");
        if (!start) return;
        var checked = {};
        Array.prototype.forEach.call(grid.querySelectorAll("input.k-hour__input"), function (i) { if (i.checked) checked[i.value] = true; });
        var blocks = blocksOf(cellsFor(start), parseInt(grid.getAttribute("data-group"), 10));
        while (grid.firstChild) grid.removeChild(grid.firstChild);
        blocks.forEach(function (b) {
            var block = el(doc, "div", "k-hours__block", { role: "group", "aria-label": b.label });
            var label = el(doc, "span", "k-hours__label k-num");
            label.textContent = b.label;
            block.appendChild(label);
            var wrap = el(doc, "div", "k-hours__cells");
            b.cells.forEach(function (c) {
                var lab = el(doc, "label", "k-hour");
                var input = el(doc, "input", "k-hour__input", { type: "checkbox", name: "hours", value: String(c.utcHour), "data-local-hour": String(c.localHour) });
                input.checked = !!checked[c.utcHour];
                var cell = el(doc, "span", "k-hour__cell k-num");
                cell.appendChild(doc.createTextNode(c.local));
                var small = el(doc, "small", "k-hour-local", { "data-utc-instant": c.iso, "aria-hidden": "true" });
                small.textContent = c.utc;
                cell.appendChild(small);
                lab.appendChild(input);
                lab.appendChild(cell);
                wrap.appendChild(lab);
            });
            block.appendChild(wrap);
            grid.appendChild(block);
        });
        var zone = browserZone();
        var note = grid.parentNode && grid.parentNode.querySelector("[data-signup-zone]");
        if (note && zone && grid.getAttribute("data-zone")) note.textContent = note.textContent.replace(grid.getAttribute("data-zone"), zone);
    }

    function browserZone() {
        try { return root.Intl.DateTimeFormat().resolvedOptions().timeZone || ""; } catch (e) { return ""; }
    }

    function chipCells(grid, chip) {
        var wanted = {};
        chip.getAttribute("data-preset-hours").split(",").forEach(function (h) { if (h !== "") wanted[h] = true; });
        return Array.prototype.filter.call(grid.querySelectorAll("input.k-hour__input"), function (i) { return wanted[i.getAttribute("data-local-hour")]; });
    }

    function syncChips(box, grid) {
        Array.prototype.forEach.call(box.querySelectorAll("[data-preset]"), function (chip) {
            var cells = chipCells(grid, chip);
            chip.setAttribute("aria-pressed", cells.length > 0 && cells.every(function (i) { return i.checked; }) ? "true" : "false");
        });
    }

    function init(scope) {
        Array.prototype.forEach.call(scope.querySelectorAll("[data-signup-grid]"), function (grid) {
            if (grid.getAttribute("data-signup-ready")) return;
            grid.setAttribute("data-signup-ready", "1");
            // A signed-in member's grid is drawn in their account zone and stays there, like the one-tap summary.
            if (!grid.getAttribute("data-keep-zone")) redraw(grid);
            var fieldset = grid.closest("[data-signup-hours]");
            var box = fieldset && fieldset.querySelector("[data-signup-presets]");
            if (!box) return;
            box.hidden = false;
            box.addEventListener("click", function (e) {
                var chip = e.target.closest("[data-preset]");
                if (!chip) return;
                var cells = chipCells(grid, chip);
                var on = !(cells.length > 0 && cells.every(function (i) { return i.checked; }));
                cells.forEach(function (i) { i.checked = on; });
                syncChips(box, grid);
            });
            grid.addEventListener("change", function () { syncChips(box, grid); });
            syncChips(box, grid);
        });
    }

    // A switched-off "I'm in" stays focusable (it explains itself) but does nothing.
    function guard(doc) {
        doc.addEventListener("click", function (e) {
            var b = e.target.closest && e.target.closest('[data-signup-join][aria-disabled="true"]');
            if (b) e.preventDefault();
        });
    }

    var api = { cellsFor: cellsFor, blocksOf: blocksOf, redraw: redraw, init: init, guard: guard };
    if (typeof module !== "undefined" && module.exports) module.exports = api;
    if (root.document) {
        init(root.document);
        guard(root.document);
        // Content swapped in by a refresh or the fetching poller.
        root.document.addEventListener("ks:swapped", function (e) { init(e.detail || root.document); });
    }
})(typeof window !== "undefined" ? window : globalThis);
