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

    // The notices that wait for data: a Pending notice, and the result of a Refresh press that is still updating (it carries the
    // same data-fetching-key attributes). The first is on a page whose data is being fetched, the second on a page that has it.
    var UPDATING = '[data-refresh-result="pending"][data-fetching-key]';

    var reloadKey = "ks-auto-reload:" + window.location.pathname + window.location.search;
    // A page whose pending notices all carry data-fetching-key is not reloaded: the poller further down asks /refresh/status and
    // swaps the content in. (Without scripts, a <noscript> refresh in the page head does the reloading.)
    var retry = document.querySelector('meta[name="retry-after"]');
    if (retry && pollable(document)) {
        // handled by the poller
    } else if (retry) {
        var seconds = parseInt(retry.getAttribute("content"), 10);
        var reloads = 0;
        try {
            reloads = parseInt(window.sessionStorage.getItem(reloadKey), 10) || 0;
        } catch (e) { /* storage blocked: no count */ }
        // A Home card following a claim run polls for it instead (see "kc batch 2: home"), so the page does not reload under it.
        var claimPolled = !!(window.fetch && window.DOMParser && document.querySelector('[data-claim-run][data-claim-status="queued"], [data-claim-run][data-claim-status="running"]'));
        var armReload = function (wait) {
            wait = Math.min(Math.max(wait, 1), 300);
            setTimeout(function () {
                try {
                    window.sessionStorage.setItem(reloadKey, String(reloads + 1));
                } catch (e) { /* storage blocked */ }
                window.location.reload();
            }, wait * 1000);
        };
        if (claimPolled) {
            // When the claim ends the home block calls this: the page's own pending wait (data-page-retry, set when some
            // other section is still pending) takes over again.
            window.kcResumeRetryAfter = function () {
                var wait = parseInt(retry.getAttribute("data-page-retry"), 10);
                if (!isNaN(wait) && reloads < MAX_AUTO_RELOADS) {
                    armReload(wait);
                } else if (!isNaN(wait)) {
                    showStalled(document.querySelector('[data-problem="Pending"]'));
                }
            };
        } else if (!isNaN(seconds) && reloads < MAX_AUTO_RELOADS) {
            armReload(seconds);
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
        // A Refresh press's result message is the text itself; a fetching notice keeps its text in .notice-text.
        var text = notice.querySelector(".notice-text") || (notice.hasAttribute("data-refresh-result") ? notice : null);
        if (stalled && text) {
            text.textContent = stalled;
        }
        enableReload(notice);
    }

    function enableReload(notice) {
        var button = notice.querySelector("[data-reload]");
        if (button && button.hidden) {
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
        function update() {
            var now = Date.now();
            // Looked up on every tick so a countdown swapped in by an in-place refresh is picked up too.
            document.querySelectorAll("time[data-countdown][datetime]").forEach(function (el) {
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

    // Replaces #main with the one in the page html (fetched from this site) and runs enhance on it, keeping the scroll position.
    // Returns true when it swapped. A page that cannot be swapped in navigates to url instead and returns null, or, when
    // fromPoller is set, returns false for a page without #main and lets the poller decide. A page that wants to reload itself
    // later (a retry-after meta) is navigated to too, unless every pending notice on it is one the poller handles.
    function swapMain(html, url, fromPoller) {
        var next = new DOMParser().parseFromString(html, "text/html");
        var fresh = next.getElementById("main");
        var main = document.getElementById("main");
        if (!fresh || !main) {
            if (fromPoller) {
                return false;
            }
            window.location.assign(url);
            return null;
        }
        if (next.querySelector('meta[name="retry-after"]') && !(fromPoller && pollersHandle(next))) {
            window.location.assign(url);
            return null;
        }
        var x = window.scrollX, y = window.scrollY;
        main.innerHTML = fresh.innerHTML;
        main.removeAttribute("aria-busy");
        if (next.title) {
            document.title = next.title;
        }
        try {
            enhance(main);
        } finally {
            // Whatever the enhancements did, the reader keeps their place and the other blocks are told (in that order). The caller
            // moves focus once this returns.
            window.scrollTo(x, y);
            announceSwapped(main);
        }
        return true;
    }

    // Tells the blocks that wire up page content once at load that new content is in (they listen for ks:swapped on the document),
    // so what was swapped in works like the original. It can never break a swap: no event support, or a listener that throws, is ignored.
    function announceSwapped(main) {
        try {
            if (typeof CustomEvent === "function" && typeof document.dispatchEvent === "function") {
                document.dispatchEvent(new CustomEvent("ks:swapped", { detail: main }));
            }
        } catch (e) { /* the swap itself is done */ }
    }

    // --- Fetching notice: ask /refresh/status until the data is ready, then swap the page content in -------
    // The notice (from _ApiProblem) carries data-fetching-key, data-poll-seconds and data-poll-max. One poller runs at a time,
    // for the first notice still waiting. It gives up (showStalled: the text and the try-again button) after data-poll-max
    // checks, after 3 failed status checks in a row, or after 3 failed page fetches (these are not reset by a good status check).
    // A page that shows "fetching" again after being swapped in starts a fresh poller, but at most MAX_AUTO_SWAPS swaps happen
    // per page load. Its text for "not found" and "unavailable" comes from the notice itself.
    var MAX_AUTO_SWAPS = 5;
    var autoSwaps = 0;
    var polling = false;
    var pollTimer = null;
    var currentRun = null; // the one poller that may act; a reply that comes back for an older one is ignored

    function pendingNotices(root) {
        return root.querySelectorAll('[data-problem="Pending"], ' + UPDATING);
    }

    // True when scripts can poll for every pending notice on the page (there is at least one, and each has a key).
    function pollable(root) {
        if (!window.fetch || !window.DOMParser) {
            return false;
        }
        var list = pendingNotices(root);
        if (!list.length) {
            return false;
        }
        for (var i = 0; i < list.length; i++) {
            if (!list[i].getAttribute("data-fetching-key")) {
                return false;
            }
        }
        return true;
    }

    // True when a page's own pollers carry everything that makes it ask to be reloaded: every waiting notice is one the fetching
    // poller handles, and what is left (nothing waiting) is a claim run the claim poller follows. Such a page is swapped in, not navigated to.
    function pollersHandle(root) {
        if (!window.fetch || !window.DOMParser) {
            return false;
        }
        var list = pendingNotices(root);
        for (var i = 0; i < list.length; i++) {
            if (!list[i].getAttribute("data-fetching-key")) {
                return false;
            }
        }
        return list.length > 0 || !!root.querySelector('[data-claim-run][data-claim-status="queued"], [data-claim-run][data-claim-status="running"]');
    }

    function intAttr(el, name, fallback, min, max) {
        var n = parseInt(el.getAttribute(name), 10);
        return isNaN(n) ? fallback : Math.min(Math.max(n, min), max);
    }

    function stopPolling() {
        polling = false;
        currentRun = null;
        if (pollTimer !== null) {
            clearTimeout(pollTimer);
            pollTimer = null;
        }
    }

    function giveUp(run) {
        if (run !== currentRun) {
            return;
        }
        stopPolling();
        if (document.body.contains(run.notice)) {
            showStalled(run.notice);
        }
    }

    function pollLater(run) {
        if (!polling || run !== currentRun) {
            return;
        }
        pollTimer = setTimeout(function () {
            pollTimer = null;
            pollOnce(run);
        }, run.seconds * 1000);
    }

    function startPolling() {
        if (polling) {
            return; // never two pollers for one page
        }
        var notice = document.querySelector('#main [data-fetching-key][data-problem="Pending"], #main ' + UPDATING);
        if (!notice || !notice.getAttribute("data-fetching-key")) {
            return;
        }
        polling = true;
        currentRun = {
            notice: notice,
            key: notice.getAttribute("data-fetching-key"),
            updating: notice.hasAttribute("data-refresh-result"),
            seconds: intAttr(notice, "data-poll-seconds", 2, 1, 30),
            max: intAttr(notice, "data-poll-max", 30, 1, 120),
            tries: 0,
            statusErrors: 0,
            pageFailures: 0
        };
        pollLater(currentRun);
    }

    function pollOnce(run) {
        if (!polling || run !== currentRun) {
            return;
        }
        if (!document.body.contains(run.notice)) {
            stopPolling(); // the notice left the page: nothing to wait for
            return;
        }
        if (run.tries >= run.max) {
            giveUp(run);
            return;
        }
        run.tries++;
        fetch("/refresh/status?resourceKey=" + encodeURIComponent(run.key), {
            credentials: "same-origin",
            cache: "no-store",
            headers: { "Accept": "application/json" }
        }).then(function (response) {
            if (!response.ok) {
                throw new Error("status " + response.status);
            }
            return response.json();
        }).then(function (body) {
            run.statusErrors = 0;
            try {
                onState(run, body && body.state);
            } catch (e) {
                giveUp(run);
            }
        }, function () {
            run.statusErrors++;
            if (run.statusErrors >= 3) {
                giveUp(run);
            } else {
                pollLater(run);
            }
        });
    }

    function onState(run, state) {
        if (run !== currentRun) {
            return;
        }
        // A Refresh press that is still updating is over as soon as the key is no longer in flight, whatever it ended as: the page
        // without the flag shows what there is.
        if (state === "ready" || (run.updating && state !== "pending")) {
            loadReadyPage(run);
        } else if (state === "notfound" || state === "unavailable") {
            finishNotice(run.notice, state);
            stopPolling();
            startPolling(); // the next notice still waiting, if any, with a fresh count
        } else {
            pollLater(run);
        }
    }

    function finishNotice(notice, state) {
        var text = notice.querySelector(".notice-text");
        var message = notice.getAttribute(state === "notfound" ? "data-notfound-text" : "data-unavailable-text");
        if (text && message) {
            text.textContent = message;
        }
        notice.setAttribute("data-problem", state === "notfound" ? "NotFound" : "Unavailable");
        notice.classList.remove("notice--wait");
        notice.classList.add(state === "notfound" ? "notice--error" : "notice--warn");
        enableReload(notice);
    }

    function pageFailed(run) {
        run.pageFailures++;
        if (run.pageFailures >= 3) {
            giveUp(run);
        } else {
            pollLater(run);
        }
    }

    function loadReadyPage(run) {
        if (autoSwaps >= MAX_AUTO_SWAPS) {
            giveUp(run);
            return;
        }
        autoSwaps++;
        // The page as it is without the refresh flag: the result message that sent us here is not part of it.
        var url = withoutFlag(window.location.href);
        fetch(url, {
            credentials: "same-origin",
            cache: "no-store",
            headers: { "Accept": "text/html" }
        }).then(function (response) {
            if (!response.ok) {
                throw new Error("page " + response.status);
            }
            return response.text();
        }).then(function (html) {
            if (run !== currentRun) {
                return;
            }
            var swapped = null;
            try {
                swapped = swapMain(html, url, true);
            } catch (e) {
                swapped = false;
            }
            if (swapped === true) {
                if (url !== window.location.href && window.history && window.history.replaceState) {
                    window.history.replaceState(window.history.state, "", url); // a reload no longer shows the message
                }
                stopPolling();
                startPolling();
            } else if (swapped === false) {
                pageFailed(run);
            } else {
                stopPolling(); // swapMain navigated to the page
            }
        }, function () {
            if (run === currentRun) {
                pageFailed(run);
            }
        });
    }

    function withoutFlag(href) {
        try {
            var u = new URL(href, window.location.href);
            u.searchParams.delete("refreshed");
            return u.toString();
        } catch (e) {
            return href;
        }
    }

    if (pollable(document)) {
        startPolling();
    }

    // --- More sheet (phone bottom bar): a native <details>; closes on an outside tap or Escape ----------
    var moreSheet = document.getElementById("more-sheet");
    if (moreSheet) {
        document.addEventListener("click", function (e) {
            if (moreSheet.open && !moreSheet.contains(e.target)) {
                moreSheet.open = false;
            }
        });
        document.addEventListener("keydown", function (e) {
            if (e.key === "Escape" && moreSheet.open) {
                moreSheet.open = false;
                moreSheet.querySelector("summary").focus();
            }
        });
    }
    // --- Menus (top navigation tabs, account button): native popovers. The browser opens and closes them (Escape, a click
    // outside, one at a time). Three additions: the button's aria-expanded follows the menu, where CSS anchor positioning
    // is missing the menu is placed under its button, and Tab leaving an open menu closes it, as a click outside would. ------------------------------------------------
    var pops = document.querySelectorAll(".kc-pop[popover]");
    var anchored = !!(window.CSS && window.CSS.supports && window.CSS.supports("position-area: block-end"));
    function placePop(pop, button) {
        var r = button.getBoundingClientRect();
        var root = document.documentElement;
        var rtl = root.dir === "rtl";
        var width = root.clientWidth;
        var gap = 8;
        // Logical edges: distance from the screen's start side to the button's start, and from its end side to the button's end.
        var start = rtl ? width - r.right : r.left;
        var end = rtl ? r.left : width - r.right;
        pop.style.setProperty("--kc-pop-top", (r.bottom + 4) + "px");
        if (pop.classList.contains("acct-pop")) {
            pop.style.setProperty("--kc-pop-end", Math.max(gap, end) + "px");
            pop.style.removeProperty("--kc-pop-start");
        } else {
            var own = pop.getBoundingClientRect().width;
            pop.style.setProperty("--kc-pop-start", Math.max(gap, Math.min(start, width - gap - own)) + "px");
            pop.style.removeProperty("--kc-pop-end");
        }
        pop.setAttribute("data-placed", "");
    }
    pops.forEach(function (pop) {
        var button = document.querySelector("[popovertarget='" + pop.id + "']");
        if (!button) {
            return;
        }
        pop.addEventListener("toggle", function (e) {
            // The button says whether its menu is open, as a disclosure button does.
            button.setAttribute("aria-expanded", e.newState === "open" ? "true" : "false");
            if (e.newState === "open" && !anchored) {
                placePop(pop, button);
            }
        });
        pop.addEventListener("focusout", function (e) {
            var to = e.relatedTarget;
            if (to && to !== button && !pop.contains(to) && pop.matches(":popover-open")) {
                pop.hidePopover();
            }
        });
    });
    // --- Confirm (details.kc-confirm): Escape backs out of an open one; focus goes back to its button when it was inside.
    // Delegated, so a confirm swapped in later works too. ---------------------------------------------------------------
    document.addEventListener("keydown", function (e) {
        if (e.key !== "Escape") {
            return;
        }
        document.querySelectorAll("details.kc-confirm[open]").forEach(function (confirm) {
            var hadFocus = confirm.contains(document.activeElement);
            confirm.open = false;
            if (hadFocus) {
                confirm.querySelector("summary").focus();
            }
        });
    });
    // Back-forward cache: a page restored from history would otherwise come back with the sheet or a menu still open.
    window.addEventListener("pageshow", function () {
        var sheet = document.getElementById("more-sheet");
        if (sheet) sheet.open = false;
        pops.forEach(function (pop) {
            try {
                if (pop.matches(":popover-open")) pop.hidePopover();
            } catch (e) { /* no popover support: nothing is open */ }
        });
    });

    // --- reCAPTCHA v3: a token for the form's action, fetched as the form is sent -------------------------
    // Tokens expire after two minutes, so one is asked for at submit time, put in the hidden field, and the form is sent
    // again. If Google's script never loaded, the form goes as it is and the server refuses it with its own message.
    document.addEventListener("submit", function (e) {
        var form = e.target;
        var field = form && form.querySelector ? form.querySelector("input[data-recaptcha-v3]") : null;
        if (!field || field.value || form.hasAttribute("data-recaptcha-fallback") || !window.grecaptcha || !window.grecaptcha.ready) {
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
        function submitWithoutToken() {
            // The server can show its normal verification message. Do not intercept the fallback submit again.
            form.setAttribute("data-recaptcha-fallback", "1");
            try {
                send();
            } finally {
                form.removeAttribute("data-recaptcha-fallback");
            }
        }
        window.grecaptcha.ready(function () {
            window.grecaptcha.execute(field.getAttribute("data-recaptcha-v3"), { action: field.getAttribute("data-recaptcha-action") || "submit" })
                .then(function (token) {
                    if (!token) {
                        submitWithoutToken();
                        return;
                    }
                    field.value = token;
                    send();
                }, submitWithoutToken);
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
                // A page that wants to reload itself later (a retry-after meta) is navigated to, unless every notice that waits on it
                // is one the poller handles: this answer is the only one that still carries the "still updating" marker (a second GET
                // would not), so it is swapped in and the poller takes over. A page that cannot be swapped is navigated to as well.
                var swapped = swapMain(html, response.url, true);
                if (swapped === false) {
                    window.location.assign(response.url);
                }
                if (swapped !== true) {
                    return;
                }
                // The answer may say the refresh is still updating: its result message then carries the poller's attributes, and the
                // one poller (never a second timer) takes over from here. A poller left over from the old content is replaced.
                stopPolling();
                startPolling();
                var main = document.getElementById("main");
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
    function utcHours(root) {
        Array.prototype.forEach.call(root.querySelectorAll("[data-utc-instant]"), function (el) {
            var local = new Date(el.getAttribute("data-utc-instant"));
            if (!local.getTimezoneOffset()) return;
            var h = local.getHours(), m = local.getMinutes();
            el.textContent = (h < 10 ? "0" : "") + h + (m ? ":" + (m < 10 ? "0" : "") + m : "");
        });
    }
    utcHours(document);
    // Content swapped in by a refresh or the fetching poller (the swap helper announces it with ks:swapped).
    document.addEventListener("ks:swapped", function (e) { utcHours(e.detail); });
})();

// Owner pages: open a folded settings group when one of its fields fails validation, so the browser can show
// the field. Both fold kinds carry the attribute: the owner settings (admin-fold) and the kc-fold cards.
(function () {
    "use strict";

    document.addEventListener("invalid", function (e) {
        var fold = e.target && e.target.closest && e.target.closest("details.admin-fold, details.kc-fold");
        if (fold && !fold.open) {
            fold.open = true;
        }
    }, true);

    // Search index rebuild (crawler page): while it runs in the background, show its progress every few seconds and
    // reload once it has ended, so the page shows the result and the button again.
    function initRebuild(root) {
    var rebuild = root.querySelector('[data-rebuild-status="running"][data-rebuild-url]');
    if (rebuild && rebuild.dataset.ksBound !== "1") {
        rebuild.dataset.ksBound = "1";
        var numbers = new Intl.NumberFormat("en-US");
        var template = rebuild.getAttribute("data-rebuild-template") || "";
        var poll = function () {
            if (!rebuild.isConnected) {
                return; // swapped out: the new element has its own poller
            }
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
                    var rate = rebuild.querySelector("[data-rebuild-rate]");
                    if (rate && s.ratePerMinute) {
                        rate.textContent = "· " + (rebuild.getAttribute("data-rebuild-rate-template") || "{0}")
                            .replace("{0}", numbers.format(Math.round(s.ratePerMinute)));
                        rate.hidden = false;
                    }
                    var etaWrap = rebuild.querySelector("[data-rebuild-eta-wrap]");
                    var etaTime = rebuild.querySelector("[data-rebuild-eta]");
                    if (etaWrap && etaTime && s.etaUtc) {
                        var eta = new Date(s.etaUtc);
                        etaTime.setAttribute("datetime", eta.toISOString());
                        etaTime.textContent = eta.toLocaleString();
                        etaWrap.hidden = false;
                    }
                    setTimeout(poll, 3000);
                })
                .catch(function () { setTimeout(poll, 10000); });
        };
        setTimeout(poll, 3000);
    }
    }

    // Start from zero (owner): "All" ticks and unticks the four group boxes, and a group box untick clears "All".
    function initReset(root) {
    var resetForm = root.querySelector("[data-reset-form]");
    if (resetForm && resetForm.dataset.ksBound !== "1") {
        resetForm.dataset.ksBound = "1";
        var allBox = resetForm.querySelector("[data-reset-all]");
        var groupBoxes = resetForm.querySelectorAll("[data-reset-group-box]");
        if (allBox) {
            allBox.addEventListener("change", function () {
                groupBoxes.forEach(function (b) { b.checked = allBox.checked; });
            });
            groupBoxes.forEach(function (b) {
                b.addEventListener("change", function () {
                    allBox.checked = Array.prototype.every.call(groupBoxes, function (x) { return x.checked; });
                });
            });
        }
    }

    // The data wipe (start from zero page): while it runs, show its progress every two seconds and reload when it ends.
    var wipe = root.querySelector('[data-reset-status="running"][data-reset-url]');
    if (wipe && wipe.dataset.ksBound !== "1") {
        wipe.dataset.ksBound = "1";
        var wipeTemplate = wipe.getAttribute("data-reset-template") || "";
        var wipePoll = function () {
            if (!wipe.isConnected) {
                return;
            }
            fetch(wipe.getAttribute("data-reset-url"), { headers: { "Accept": "application/json" }, credentials: "same-origin" })
                .then(function (res) { return res.ok ? res.json() : null; })
                .then(function (s) {
                    if (!s) {
                        return;
                    }
                    if (s.state !== "running") {
                        window.location.reload();
                        return;
                    }
                    var progress = wipe.querySelector("[data-reset-progress]");
                    if (progress) {
                        progress.textContent = wipeTemplate
                            .replace("{0}", String(s.tablesDone))
                            .replace("{1}", String(s.tablesTotal));
                    }
                    setTimeout(wipePoll, 2000);
                })
                .catch(function () { setTimeout(wipePoll, 10000); });
        };
        setTimeout(wipePoll, 2000);
    }
    }

    function initOwnerPage(root) {
        initRebuild(root);
        initReset(root);
    }
    initOwnerPage(document);
    document.addEventListener("ks:swapped", function (e) { initOwnerPage(e.detail); });
})();

// Live search: a field with data-suggest-url shows stored matches under it while the visitor types, so results
// appear without pressing the button. The list is a combobox popup: arrows move, Enter opens, Escape closes.
(function () {
    "use strict";

    var seq = 0;

    function setup(input) {
        if (input.dataset.suggestReady === "1") {
            return; // already wired (a page swapped in again, or the initializer ran twice)
        }
        input.dataset.suggestReady = "1";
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
            close();
            box.innerHTML = "";
            status.textContent = "";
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
        document.addEventListener("click", function onClick(e) {
            if (!input.isConnected) {
                document.removeEventListener("click", onClick); // the field was swapped out
                box.remove();
                status.remove();
                return;
            }
            if (!box.contains(e.target) && e.target !== input) close();
        });
        if (form) {
            form.addEventListener("submit", function () { close(); });
        }
    }

    function setupAll(root) {
        Array.prototype.forEach.call(root.querySelectorAll("input[data-suggest-url]"), setup);
    }

    setupAll(document);
    // Fields in content swapped in by a refresh or the fetching poller.
    document.addEventListener("ks:swapped", function (e) { setupAll(e.detail); });
})();

/* ==== kc batch 2: home ==== */
// The gift claim, and the "Redeem now" notice on the gift codes page. The first submit disables its button and marks it busy, so a double tap cannot send the claim twice;
// a page restored from the back-forward cache gets its button back. While a claim run is active the card follows it:
// it asks /claims/run/{id} every data-poll-seconds, shows "Claiming... n of m", and when the run ends swaps in the
// fresh card from "/" (same-origin only) and moves focus to its result. After three failed requests in a row it stops
// and shows the card's Reload button. Without fetch, or without scripts, the page's retry-after reload does the job.
(function () {
    "use strict";

    var MAX_ERRORS = 3;
    var timer = null;
    var errors = 0;
    var refreshErrors = 0;

    function claimButton(form) {
        return form.querySelector('button[type="submit"]');
    }

    function guard(form) {
        if (form.dataset.kcGuarded === "1") {
            return;
        }
        form.dataset.kcGuarded = "1";
        form.addEventListener("submit", function (event) {
            var button = claimButton(form);
            if (!button) {
                return;
            }
            if (form.dataset.kcSubmitted === "1") {
                event.preventDefault();
                return;
            }
            form.dataset.kcSubmitted = "1";
            button.setAttribute("aria-busy", "true");
            button.disabled = true;
        });
    }

    // Bound on the form itself (not on document), so it does not compete with the page-wide submit handlers above.
    function guardForms(root) {
        Array.prototype.forEach.call(root.querySelectorAll('form[action="/home/claim"]'), guard);
    }

    // The element following a run: the Home gift card, or the progress notice on the gift codes page.
    function activeCard() {
        var card = document.querySelector("[data-claim-run]");
        var status = card && card.getAttribute("data-claim-status");
        if (card && /^\d+$/.test(card.getAttribute("data-claim-run") || "") && (status === "queued" || status === "running")) {
            return card;
        }
        return null;
    }

    function pollDelay(card) {
        var seconds = parseInt(card.getAttribute("data-poll-seconds"), 10);
        return Math.min(Math.max(isNaN(seconds) ? 2 : seconds, 1), 30) * 1000;
    }

    function stop() {
        if (timer) {
            window.clearTimeout(timer);
            timer = null;
        }
    }

    function schedule(card) {
        stop();
        timer = window.setTimeout(poll, pollDelay(card));
    }

    function giveUp(card) {
        stop();
        var button = card.querySelector("[data-claim-reload]");
        if (button) {
            button.hidden = false;
            if (!button.dataset.kcBound) {
                button.dataset.kcBound = "1";
                button.addEventListener("click", function () {
                    window.location.reload();
                });
            }
        }
    }

    function showProgress(card, data) {
        var box = card.querySelector("[data-claim-progress]");
        var line = box && (box.tagName === "P" ? box : box.querySelector("p"));
        var template = box && box.getAttribute("data-progress-text");
        if (!line || !template || !data || !Array.isArray(data.codes)) {
            return;
        }
        var done = data.codes.filter(function (c) {
            return c && c.result !== null && c.result !== undefined;
        }).length;
        var text = template.replace("{0}", String(done)).replace("{1}", String(data.codes.length));
        if (line.textContent !== text) {
            line.textContent = text;
        }
    }

    // A failed status poll is tried again at the poll interval; after MAX_ERRORS in a row the script gives up.
    function failed(card) {
        errors += 1;
        if (errors >= MAX_ERRORS) {
            giveUp(card);
        } else {
            schedule(card);
        }
    }

    // The run ended (the status endpoint said so). The page is refreshed at most MAX_ERRORS times: a failed refresh counts
    // here and is not cleared by polling (polling has stopped), so a page that cannot be refreshed ends on the Reload button.
    function refreshFailed(card, runId) {
        refreshErrors += 1;
        if (refreshErrors >= MAX_ERRORS) {
            giveUp(card);
            return;
        }
        stop();
        timer = window.setTimeout(function () {
            timer = null;
            refreshCard(card, runId);
        }, pollDelay(card));
    }

    // A page that follows its run in its address (data-claim-done="reload") reloads; the Home card is replaced with the
    // server's own for it, read fresh from the network. A refreshed page that still shows this run as active, although the
    // status said it ended, is a stale page: it counts as a failed refresh and is not swapped in.
    function refreshCard(card, runId) {
        if (card.getAttribute("data-claim-done") === "reload") {
            window.location.reload();
            return;
        }
        fetch("/", { credentials: "same-origin", cache: "no-store", headers: { Accept: "text/html" } })
            .then(function (response) {
                if (!response.ok || new URL(response.url, window.location.href).origin !== window.location.origin) {
                    throw new Error("card");
                }
                return response.text();
            })
            .then(function (html) {
                var current = document.getElementById(card.id);
                if (!current) {
                    return;
                }
                var fresh = new DOMParser().parseFromString(html, "text/html").getElementById(card.id);
                var status = fresh && fresh.getAttribute("data-claim-status");
                if (!fresh || (fresh.getAttribute("data-claim-run") === runId && (status === "queued" || status === "running"))) {
                    throw new Error("card");
                }
                var next = document.importNode(fresh, true);
                current.replaceWith(next);
                guardForms(next);
                errors = 0;
                refreshErrors = 0;
                if (!activeCard() && typeof window.kcResumeRetryAfter === "function") {
                    window.kcResumeRetryAfter(); // another section may still be pending: its reload resumes
                }
                var result = next.querySelector('[role="status"]');
                if (result) {
                    result.setAttribute("tabindex", "-1");
                    result.focus({ preventScroll: true });
                }
                start();
            })
            .catch(function () {
                if (document.body.contains(card)) {
                    refreshFailed(card, runId);
                }
            });
    }

    function poll() {
        timer = null;
        var card = activeCard();
        if (!card) {
            return;
        }
        var runId = card.getAttribute("data-claim-run");
        fetch("/claims/run/" + runId, {
            credentials: "same-origin",
            cache: "no-store",
            headers: { Accept: "application/json" }
        })
            .then(function (response) {
                if (!response.ok) {
                    throw new Error("status");
                }
                return response.json();
            })
            .then(function (data) {
                if (!document.body.contains(card)) {
                    return; // the card was replaced or removed meanwhile
                }
                errors = 0;
                showProgress(card, data);
                if (data && (data.status === "queued" || data.status === "running")) {
                    schedule(card);
                } else {
                    refreshCard(card, runId);
                }
            })
            .catch(function () {
                if (document.body.contains(card)) {
                    failed(card);
                }
            });
    }

    function start() {
        stop();
        var card = activeCard();
        if (card && window.fetch && window.DOMParser) {
            schedule(card);
        }
    }

    if (document.querySelectorAll) {
        guardForms(document);
        start();
        // Content swapped in by a refresh or the fetching poller (the swap helper announces it with ks:swapped): the claim forms
        // are guarded again and a run shown in it is followed. The poller of the page it replaced is stopped first (its card is gone).
        document.addEventListener("ks:swapped", function (e) {
            guardForms(e.detail);
            errors = 0;
            refreshErrors = 0;
            start();
        });
    }

    window.addEventListener("pageshow", function (event) {
        if (!event.persisted) {
            return;
        }
        var forms = document.querySelectorAll('form[action="/home/claim"][data-kc-submitted="1"]');
        Array.prototype.forEach.call(forms, function (form) {
            var button = claimButton(form);
            delete form.dataset.kcSubmitted;
            if (button) {
                button.removeAttribute("aria-busy");
                button.disabled = false;
            }
        });
        // A page restored from the cache has lost its timers (and its run may have ended): start over.
        errors = 0;
        refreshErrors = 0;
        start();
    });
})();
/* ==== end kc batch 2 ==== */
