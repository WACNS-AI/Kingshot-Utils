// Shell behaviour: header clocks, local-time conversion, retry-after reload, language auto-submit, in-place data refresh.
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

    function localTimes(root) {
        root.querySelectorAll("time[data-local][datetime]").forEach(function (el) {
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
    }

    // --- <meta name="retry-after" content="N"> -> reload after N seconds ----------
    // At most MAX_AUTO_RELOADS automatic reloads per URL (counted in sessionStorage); after that the Pending notice
    // swaps its "refreshes by itself" sentence for its data-stalled-text and shows its [data-reload] button, which
    // clears the count and reloads. A page without the meta (data arrived) resets the count for its URL.
    var MAX_AUTO_RELOADS = 12;
    var reloadKey = "ks-auto-reload:" + window.location.pathname + window.location.search;
    var retry = document.querySelector('meta[name="retry-after"]');
    if (retry) {
        var seconds = parseInt(retry.getAttribute("content"), 10);
        var reloads = 0;
        try {
            reloads = parseInt(window.sessionStorage.getItem(reloadKey), 10) || 0;
        } catch (e) { /* storage blocked: no count */ }
        if (!isNaN(seconds) && reloads < MAX_AUTO_RELOADS) {
            seconds = Math.min(Math.max(seconds, 1), 300);
            setTimeout(function () {
                try {
                    window.sessionStorage.setItem(reloadKey, String(reloads + 1));
                } catch (e) { /* storage blocked */ }
                window.location.reload();
            }, seconds * 1000);
        } else if (reloads >= MAX_AUTO_RELOADS) {
            showStalled(document.querySelector('[data-problem="Pending"]'));
        }
    } else {
        try {
            window.sessionStorage.removeItem(reloadKey);
        } catch (e) { /* storage blocked */ }
    }

    function showStalled(notice) {
        if (!notice) {
            return;
        }
        var stalled = notice.getAttribute("data-stalled-text");
        var text = notice.querySelector(".notice-text");
        if (stalled && text) {
            text.textContent = stalled;
        }
        var button = notice.querySelector("[data-reload]");
        if (button) {
            button.hidden = false;
            button.addEventListener("click", function () {
                try {
                    window.sessionStorage.removeItem(reloadKey);
                } catch (e) { /* storage blocked */ }
                window.location.reload();
            });
        }
    }

    // --- Selects that submit their form on change (language switch) --------------
    // A pointer or native-picker choice submits at once. Arrow keys on a closed select fire "change" for every option
    // passed, so a keyboard change does not submit (WCAG 3.2.2): it shows the form's [data-autosubmit-go] button,
    // and Enter on the select submits.
    function submitForm(form) {
        if (form.requestSubmit) {
            form.requestSubmit();
        } else {
            form.submit();
        }
    }

    function autoSubmits(root) {
        root.querySelectorAll("select[data-autosubmit]").forEach(function (select) {
            var viaKeys = false;
            var pending = false;
            select.addEventListener("pointerdown", function () {
                viaKeys = false;
            });
            select.addEventListener("keydown", function (e) {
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
            select.addEventListener("change", function () {
                var form = select.form;
                if (!form) {
                    return;
                }
                if (viaKeys) {
                    pending = true;
                    var go = form.querySelector("[data-autosubmit-go]");
                    if (go) {
                        go.setAttribute("data-shown", "");
                    }
                    return;
                }
                submitForm(form);
            });
        });
    }

    // --- Copy buttons: button[data-copy="value"] ----------------------------------
    // The clipboard API first; where it is missing or refused, a temporary textarea and execCommand("copy"). The
    // result is spoken through #copy-status (texts in its data-copied / data-copy-failed) and the button is marked
    // data-copied for two seconds.
    function announce(attribute) {
        var region = document.getElementById("copy-status");
        if (region) {
            region.textContent = region.getAttribute(attribute) || "";
        }
    }

    function markCopied(button) {
        button.setAttribute("data-copied", "");
        announce("data-copied");
        setTimeout(function () { button.removeAttribute("data-copied"); }, 2000);
    }

    function copyWithTextarea(text) {
        try {
            var area = document.createElement("textarea");
            area.value = text;
            area.setAttribute("readonly", "");
            area.style.position = "fixed";
            area.style.insetInlineStart = "-9999px";
            document.body.appendChild(area);
            area.select();
            var done = document.execCommand("copy");
            document.body.removeChild(area);
            return done;
        } catch (e) {
            return false;
        }
    }

    document.addEventListener("click", function (e) {
        var button = e.target && e.target.closest ? e.target.closest("[data-copy]") : null;
        var text = button ? button.getAttribute("data-copy") : null;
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

        var clipboard = window.navigator && window.navigator.clipboard;
        if (clipboard && clipboard.writeText) {
            clipboard.writeText(text).then(function () { markCopied(button); }, fallback);
        } else {
            fallback();
        }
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

    function sortables(root) {
        root.querySelectorAll("table[data-sortable]").forEach(function (table) {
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
                    syncProxies(table);
                });
            });
        });
    }

    // --- Sort buttons outside a table: button[data-sort-proxy="<column index>"][aria-controls="<table id>"] --
    // They press the column's own header button, for columns hidden on narrow screens.
    function headerCell(table, proxy) {
        var head = table && table.tHead && table.tHead.rows[0];
        return head ? head.cells[parseInt(proxy.getAttribute("data-sort-proxy"), 10)] : null;
    }

    function syncProxies(table) {
        if (!table.id) {
            return;
        }
        document.querySelectorAll('button[data-sort-proxy][aria-controls="' + table.id + '"]').forEach(function (proxy) {
            var th = headerCell(table, proxy);
            var dir = th ? th.getAttribute("aria-sort") || "none" : "none";
            proxy.setAttribute("aria-pressed", dir === "none" ? "false" : "true");
            proxy.setAttribute("data-dir", dir);
        });
    }

    function sortProxies(root) {
        root.querySelectorAll("button[data-sort-proxy][aria-controls]").forEach(function (proxy) {
            proxy.addEventListener("click", function () {
                var th = headerCell(document.getElementById(proxy.getAttribute("aria-controls")), proxy);
                var button = th && th.querySelector("button");
                if (button) {
                    button.click();
                }
            });
        });
    }

    // --- Countdowns: <time data-countdown datetime="..."> -> "HH:MM:SS" until then ---------
    // Hours run past 24 ("51:03:12") so the text needs no words. A daily-reset countdown
    // (inside [data-calendar-reset]) rolls over to the next day when it reaches zero.
    function pad(n) {
        return (n < 10 ? "0" : "") + n;
    }

    function countdowns() {
        var els = document.querySelectorAll("time[data-countdown][datetime]");
        if (!els.length) {
            return;
        }
        function update() {
            var now = Date.now();
            els.forEach(function (el) {
                var until = new Date(el.getAttribute("datetime")).getTime();
                if (isNaN(until)) {
                    return;
                }
                if (until <= now && el.closest("[data-calendar-reset]")) {
                    until += Math.ceil((now - until + 1) / 86400000) * 86400000;
                    el.setAttribute("datetime", new Date(until).toISOString());
                }
                var left = Math.max(0, Math.floor((until - now) / 1000));
                el.textContent = pad(Math.floor(left / 3600)) + ":" + pad(Math.floor(left / 60) % 60) + ":" + pad(left % 60);
            });
        }
        update();
        setInterval(update, 1000);
    }

    countdowns();

    // Everything that wires up page content. Runs on the whole document at load and again on content swapped in by a refresh.
    function enhance(root) {
        localTimes(root);
        autoSubmits(root);
        sortables(root);
        sortProxies(root);
    }

    enhance(document);

    // --- Top menu: links that do not fit go into "More" -----------------------------
    // Shows every link, then, while the row overflows, hides links from the end (the current page's link last) and
    // shows each hidden one in the "More" menu instead. Runs again whenever the header changes size.
    function fitTopnav() {
        var nav = document.querySelector("[data-topnav]");
        var more = nav && nav.querySelector("[data-topnav-more]");
        if (!nav || !more) {
            return;
        }
        var links = Array.prototype.slice.call(nav.querySelectorAll(":scope > .topnav-link[data-nav]"));
        var items = {};
        Array.prototype.forEach.call(more.querySelectorAll("[data-nav-more]"), function (li) {
            items[li.getAttribute("data-nav-more")] = li;
        });

        function setHidden(link, hide) {
            link.hidden = hide;
            var item = items[link.getAttribute("data-nav")];
            if (item) {
                item.hidden = !hide;
            }
        }

        links.forEach(function (link) { setHidden(link, false); });
        more.hidden = true;
        if (getComputedStyle(nav).display === "none" || nav.scrollWidth <= nav.clientWidth) {
            return;
        }

        more.hidden = false;
        // Hide the current page's link only when everything else is already hidden.
        var order = links.filter(function (l) { return !l.hasAttribute("aria-current"); }).reverse()
            .concat(links.filter(function (l) { return l.hasAttribute("aria-current"); }));
        for (var i = 0; i < order.length && nav.scrollWidth > nav.clientWidth; i++) {
            setHidden(order[i], true);
        }
        var button = more.querySelector("button");
        if (button) {
            button.classList.toggle("is-active", !!more.querySelector("li:not([hidden]) [aria-current]"));
        }
    }

    // Wired only on pages with the top menu (and so never in the script tests' stub page).
    if (document.querySelector("[data-topnav]")) {
        fitTopnav();
        var shellBar = document.querySelector(".shell-bar");
        if (window.ResizeObserver && shellBar) {
            var lastWidth = -1;
            new ResizeObserver(function (entries) {
                var w = Math.round(entries[0].contentRect.width);
                if (w !== lastWidth) {
                    lastWidth = w;
                    fitTopnav();
                }
            }).observe(shellBar);
        } else if (window.addEventListener) {
            window.addEventListener("resize", fitTopnav);
        }
        if (document.fonts && document.fonts.ready) {
            document.fonts.ready.then(fitTopnav);
        }
    }
    // --- reCAPTCHA v3: a token for the form's action, fetched as the form is sent -------------------------
    // Tokens expire after two minutes, so one is asked for at submit time, put in the hidden field, and the form is sent
    // again. If Google's script never loaded, the form goes as it is and the server refuses it with its own message.
    document.addEventListener("submit", function (e) {
        var form = e.target;
        var field = form && form.querySelector ? form.querySelector("input[data-recaptcha-v3]") : null;
        if (!field || field.value || !window.grecaptcha || !window.grecaptcha.ready) {
            return;
        }
        e.preventDefault();
        if (form.getAttribute("data-recaptcha-busy")) {
            return;
        }
        form.setAttribute("data-recaptcha-busy", "1");
        var submitter = e.submitter || null;
        function send() {
            form.removeAttribute("data-recaptcha-busy");
            if (form.requestSubmit) {
                form.requestSubmit(submitter && submitter.form === form ? submitter : undefined);
            } else {
                form.submit();
            }
        }
        window.grecaptcha.ready(function () {
            window.grecaptcha.execute(field.getAttribute("data-recaptcha-v3"), { action: field.getAttribute("data-recaptcha-action") || "submit" })
                .then(function (token) { field.value = token; send(); }, send);
        });
    }, true);

    // --- Refresh in place: form.data-status-form ---------------------------------
    // The form posts to /refresh, which answers 303 to the same page with ?refreshed=<flag>. Instead of navigating, the
    // POST runs in the background (fetch follows the redirect), and the page's <main> is replaced with the one from the
    // answer, which already holds the fresh data and the result message. The address bar keeps its URL, so a reload does
    // not show the message again. Any failure falls back to the browser's own navigation, so the button always works.
    document.addEventListener("submit", function (e) {
        var form = e.target;
        if (!form || !form.classList || !form.classList.contains("data-status-form") || !window.fetch || !window.DOMParser) {
            return;
        }
        e.preventDefault();
        if (form.getAttribute("aria-busy") === "true") {
            return;
        }
        var button = form.querySelector("button[type=submit]");
        var label = button ? button.textContent : "";
        // The whole page content is busy too: assistive tech is told, and CSS shows the data blocks as placeholders.
        var page = document.getElementById("main");
        form.setAttribute("aria-busy", "true");
        if (page) {
            page.setAttribute("aria-busy", "true");
        }
        if (button) {
            button.disabled = true;
            button.classList.add("is-busy");
            if (button.getAttribute("data-busy-label")) {
                button.textContent = button.getAttribute("data-busy-label");
            }
        }

        function restore() {
            form.removeAttribute("aria-busy");
            if (page) {
                page.removeAttribute("aria-busy");
            }
            if (button) {
                button.disabled = false;
                button.classList.remove("is-busy");
                button.textContent = label;
            }
        }

        fetch(form.action, {
            method: "POST",
            body: new FormData(form),
            credentials: "same-origin",
            headers: { "Accept": "text/html" }
        }).then(function (response) {
            // The refresh ran and the page behind the redirect failed to render: show that page the normal way.
            if (!response.ok) {
                if (response.redirected) {
                    window.location.assign(response.url);
                } else {
                    restore();
                    form.submit();
                }
                return null;
            }
            return response.text().then(function (html) {
                var next = new DOMParser().parseFromString(html, "text/html");
                var fresh = next.getElementById("main");
                var main = document.getElementById("main");
                // A page that wants to reload itself later (MightPulse still fetching) keeps its retry logic: navigate.
                if (!fresh || !main || next.querySelector('meta[name="retry-after"]')) {
                    window.location.assign(response.url);
                    return;
                }
                var x = window.scrollX, y = window.scrollY;
                main.innerHTML = fresh.innerHTML;
                main.removeAttribute("aria-busy");
                if (next.title) {
                    document.title = next.title;
                }
                enhance(main);
                window.scrollTo(x, y);
                var result = main.querySelector("[data-refresh-result]");
                if (result) {
                    result.setAttribute("tabindex", "-1");
                    result.focus({ preventScroll: true });
                }
            });
        }).catch(function () {
            restore();
            form.submit(); // HTMLFormElement.submit() does not fire "submit", so this is the plain post
        });
    });
})();

// Sign-up hours are asked in UTC (the game's clock); each hour also shows the visitor's own time under it.
(function () {
    "use strict";
    var offset = -new Date().getTimezoneOffset();
    if (offset === 0) return;
    Array.prototype.forEach.call(document.querySelectorAll("[data-utc-hour]"), function (el) {
        var minutes = ((parseInt(el.getAttribute("data-utc-hour"), 10) * 60 + offset) % 1440 + 1440) % 1440;
        var h = Math.floor(minutes / 60), m = minutes % 60;
        el.textContent = (h < 10 ? "0" : "") + h + (m ? ":" + (m < 10 ? "0" : "") + m : "");
    });
})();

// Owner pages: keep the page heading in step with the in-page tab, and open a folded settings group
// when one of its fields fails validation, so the browser can show the field.
(function () {
    "use strict";

    var title = document.querySelector("[data-admin-title]");

    // Rows that scroll sideways on phones: bring the current item into view and fade the cut-off edge.
    Array.prototype.forEach.call(document.querySelectorAll(".admin-cats, .admin-subnav"), function (row) {
        var current = row.querySelector(".active");
        if (current && row.scrollWidth > row.clientWidth) {
            current.scrollIntoView({ block: "nearest", inline: "center" });
        }
        function edge() {
            var max = row.scrollWidth - row.clientWidth;
            row.classList.toggle("is-cut", max > 1 && Math.abs(row.scrollLeft) < max - 1);
        }
        edge();
        row.addEventListener("scroll", edge, { passive: true });
        window.addEventListener("resize", edge);
    });
    document.addEventListener("shown.bs.tab", function (e) {
        var label = e.target && e.target.getAttribute("data-admin-label");
        if (title && label) {
            title.textContent = label;
        }
    });

    document.addEventListener("invalid", function (e) {
        var fold = e.target && e.target.closest && e.target.closest("details.admin-fold");
        if (fold && !fold.open) {
            fold.open = true;
        }
    }, true);

    // Search index rebuild (crawler page): while it runs in the background, show its progress every few seconds and
    // reload once it has ended, so the page shows the result and the button again.
    var rebuild = document.querySelector('[data-rebuild-status="running"][data-rebuild-url]');
    if (rebuild) {
        var numbers = new Intl.NumberFormat("en-US");
        var template = rebuild.getAttribute("data-rebuild-template") || "";
        var poll = function () {
            fetch(rebuild.getAttribute("data-rebuild-url"), { headers: { "Accept": "application/json" }, credentials: "same-origin" })
                .then(function (res) { return res.ok ? res.json() : null; })
                .then(function (s) {
                    if (!s) {
                        return;
                    }
                    if (s.state !== "running") {
                        window.location.reload();
                        return;
                    }
                    var progress = rebuild.querySelector("[data-rebuild-progress]");
                    if (progress && s.total !== null && s.total !== undefined) {
                        progress.textContent = template
                            .replace("{0}", numbers.format(s.processed))
                            .replace("{1}", numbers.format(s.total));
                    }
                    setTimeout(poll, 3000);
                })
                .catch(function () { setTimeout(poll, 10000); });
        };
        setTimeout(poll, 3000);
    }
})();

// Live search: a field with data-suggest-url shows stored matches under it while the visitor types, so results
// appear without pressing the button. The list is a combobox popup: arrows move, Enter opens, Escape closes.
(function () {
    "use strict";

    var seq = 0;

    function setup(input) {
        var url = input.getAttribute("data-suggest-url");
        var min = parseInt(input.getAttribute("data-suggest-min") || "1", 10);
        var form = input.form;
        var id = "suggest-" + (++seq);
        var box = document.createElement("div");
        box.className = "suggest";
        box.id = id;
        box.hidden = true;
        var status = document.createElement("p");
        status.className = "visually-hidden";
        status.setAttribute("role", "status");
        var anchor = input.closest(".id-form-row") || input;
        anchor.insertAdjacentElement("afterend", box);
        box.insertAdjacentElement("afterend", status);

        input.setAttribute("role", "combobox");
        input.setAttribute("aria-autocomplete", "list");
        input.setAttribute("aria-expanded", "false");
        input.setAttribute("aria-controls", id);

        var timer = null;
        var controller = null;
        var cache = {};
        var active = -1;

        function options() {
            return Array.prototype.slice.call(box.querySelectorAll("[role=option]"));
        }

        function close() {
            box.hidden = true;
            input.setAttribute("aria-expanded", "false");
            input.removeAttribute("aria-activedescendant");
            active = -1;
        }

        function show(html) {
            box.innerHTML = html;
            var root = box.querySelector("[data-suggest-results]");
            if (!root || !root.children.length) {
                close();
                return;
            }
            options().forEach(function (o, i) { o.id = id + "-o" + i; });
            box.hidden = false;
            input.setAttribute("aria-expanded", options().length ? "true" : "false");
            active = -1;
            status.textContent = root.getAttribute("data-suggest-status") || "";
        }

        function move(step) {
            var list = options();
            if (!list.length) return;
            if (active >= 0) list[active].classList.remove("is-active");
            active = (active + step + list.length) % list.length;
            list[active].classList.add("is-active");
            list[active].scrollIntoView({ block: "nearest" });
            input.setAttribute("aria-activedescendant", list[active].id);
        }

        function load() {
            var q = input.value.trim();
            if (q.length < min) {
                close();
                return;
            }
            if (cache[q] !== undefined) {
                show(cache[q]);
                return;
            }
            if (controller) controller.abort();
            controller = typeof AbortController === "function" ? new AbortController() : null;
            fetch(url + "?q=" + encodeURIComponent(q), {
                credentials: "same-origin",
                headers: { "X-Requested-With": "fetch" },
                signal: controller ? controller.signal : undefined
            }).then(function (r) {
                return r.ok ? r.text() : "";
            }).then(function (html) {
                if (html.indexOf("data-suggest-results") < 0) html = "";
                cache[q] = html;
                if (input.value.trim() === q) show(html);
            }).catch(function () { /* aborted or offline: the button still works */ });
        }

        input.addEventListener("input", function () {
            clearTimeout(timer);
            timer = setTimeout(load, 220);
        });
        input.addEventListener("focus", function () {
            if (box.innerHTML && input.value.trim().length >= min) {
                box.hidden = false;
                input.setAttribute("aria-expanded", options().length ? "true" : "false");
            }
        });
        input.addEventListener("keydown", function (e) {
            if (e.key === "ArrowDown" || e.key === "ArrowUp") {
                if (box.hidden) { load(); return; }
                e.preventDefault();
                move(e.key === "ArrowDown" ? 1 : -1);
            } else if (e.key === "Enter" && !box.hidden && active >= 0) {
                e.preventDefault();
                window.location.assign(options()[active].href);
            } else if (e.key === "Escape" && !box.hidden) {
                e.preventDefault();
                close();
            }
        });
        document.addEventListener("click", function (e) {
            if (!box.contains(e.target) && e.target !== input) close();
        });
        if (form) {
            form.addEventListener("submit", function () { close(); });
        }
    }

    Array.prototype.forEach.call(document.querySelectorAll("input[data-suggest-url]"), setup);
})();
