// Shell behaviour: header clocks, local-time conversion, retry-after reload, language auto-submit.
(function () {
    "use strict";

    var lang = document.documentElement.lang || undefined;
    // Latin digits everywhere, matching the numbers the server renders. For Arabic the server also uses "."
    // decimals and "," grouping; a number formatter added here must do the same (Intl.NumberFormat("en-US")).
    var digits = { numberingSystem: "latn" };

    function fmt(options) {
        try {
            return new Intl.DateTimeFormat(lang, Object.assign({}, digits, options));
        } catch (e) {
            return new Intl.DateTimeFormat(undefined, options);
        }
    }

    // --- Clocks -----------------------------------------------------------------
    var utcEl = document.getElementById("utc-clock");
    var localEl = document.getElementById("local-clock");
    var utcFmt = fmt({ hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone: "UTC" });
    var localFmt = fmt({ hour: "2-digit", minute: "2-digit", hourCycle: "h23" });
    var localDiffers = new Date().getTimezoneOffset() !== 0;

    if (localEl && localDiffers) {
        localEl.parentElement.hidden = false;
    }

    function tick() {
        var now = new Date();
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

    // --- <time data-local datetime="..."> -> viewer's local time -------------------
    // data-local="date" shows the date only, "time" the time only, anything else both.
    var localFormats = {
        date: fmt({ day: "numeric", month: "short" }),
        time: fmt({ hour: "2-digit", minute: "2-digit" }),
        both: fmt({ weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" })
    };
    var utcTitle = fmt({ dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });

    document.querySelectorAll("time[data-local][datetime]").forEach(function (el) {
        var when = new Date(el.getAttribute("datetime"));
        if (isNaN(when.getTime())) {
            return;
        }
        var mode = el.getAttribute("data-local");
        var f = localFormats[mode] || localFormats.both;
        el.textContent = f.format(when);
        if (!el.title) {
            el.title = utcTitle.format(when) + " UTC";
        }
    });

    // --- <meta name="retry-after" content="N"> -> reload after N seconds ----------
    var retry = document.querySelector('meta[name="retry-after"]');
    if (retry) {
        var seconds = parseInt(retry.getAttribute("content"), 10);
        if (!isNaN(seconds)) {
            seconds = Math.min(Math.max(seconds, 1), 300);
            setTimeout(function () { window.location.reload(); }, seconds * 1000);
        }
    }

    // --- Selects that submit their form on change (language switch) --------------
    document.querySelectorAll("select[data-autosubmit]").forEach(function (select) {
        select.addEventListener("change", function () {
            var form = select.form;
            if (!form) {
                return;
            }
            if (form.requestSubmit) {
                form.requestSubmit();
            } else {
                form.submit();
            }
        });
    });

    // --- Sortable tables: <table data-sortable>, th[data-sort="num|text"] holding a <button> --
    // Cells sort by data-value when present (raw numbers), else by text. Empty values stay last.
    // Numbers sort high to low first unless the header says data-sort-first="ascending" (ranks).
    function sortValue(cell) {
        if (!cell) {
            return "";
        }
        var v = cell.getAttribute("data-value");
        return (v === null ? cell.textContent : v).trim();
    }

    document.querySelectorAll("table[data-sortable]").forEach(function (table) {
        var body = table.tBodies[0];
        if (!body) {
            return;
        }
        var headers = table.querySelectorAll("thead th[data-sort]");
        var collator = new Intl.Collator(lang, { numeric: true, sensitivity: "base" });

        headers.forEach(function (th) {
            var button = th.querySelector("button");
            if (!button) {
                return;
            }
            button.addEventListener("click", function () {
                var index = th.cellIndex;
                var numeric = th.getAttribute("data-sort") === "num";
                var current = th.getAttribute("aria-sort");
                var first = th.getAttribute("data-sort-first") || (numeric ? "descending" : "ascending");
                var dir = current === "ascending" ? "descending"
                    : current === "descending" ? "ascending"
                    : first;

                headers.forEach(function (h) { h.setAttribute("aria-sort", "none"); });
                th.setAttribute("aria-sort", dir);

                var rows = Array.prototype.slice.call(body.rows);
                rows.sort(function (a, b) {
                    var va = sortValue(a.cells[index]);
                    var vb = sortValue(b.cells[index]);
                    if (va === "" || vb === "") {
                        return (va === "") - (vb === "");
                    }
                    var c = numeric ? Number(va) - Number(vb) : collator.compare(va, vb);
                    return dir === "ascending" ? c : -c;
                });
                rows.forEach(function (row) { body.appendChild(row); });
            });
        });
    });
})();
