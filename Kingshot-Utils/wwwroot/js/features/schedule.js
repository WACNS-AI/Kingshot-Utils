// The schedule page's soft refresh: every data-refresh-seconds the list fragment is fetched and swapped in, so "live now" and
// "next up" stay current without a reload. Folds the reader opened stay open, the scroll position stays, and ks:swapped tells the
// other modules (local times, countdowns) to wire up what came in. A failed fetch or a hidden tab does nothing and tries again.
import { first } from "../shared/once.js";

if (first("schedule") && "fetch" in window) {
    function box() {
        return document.querySelector("[data-schedule-list]");
    }

    function openFolds(root) {
        return Array.prototype.map.call(root.querySelectorAll("details[open][id]"), function (d) { return d.id; });
    }

    function swap(root, html) {
        var open = openFolds(root);
        var scrollX = window.scrollX, scrollY = window.scrollY;
        root.innerHTML = html;
        open.forEach(function (id) {
            var d = document.getElementById(id);
            if (d && d.tagName === "DETAILS") {
                d.open = true;
            }
        });
        try {
            document.dispatchEvent(new CustomEvent("ks:swapped", { detail: root }));
        } catch (e) { /* the swap itself is done */ }
        window.scrollTo(scrollX, scrollY);
    }

    function cycle() {
        var root = box();
        if (!root) {
            return;
        }
        var seconds = parseInt(root.getAttribute("data-refresh-seconds"), 10);
        var src = root.getAttribute("data-schedule-src");
        if (!(seconds > 0) || !src) {
            return;
        }
        var next = function () { window.setTimeout(cycle, seconds * 1000); };
        if (document.hidden) {
            next();
            return;
        }
        fetch(src, { credentials: "same-origin", headers: { "X-Requested-With": "fetch" } })
            .then(function (response) { return response.ok ? response.text() : null; })
            .then(function (html) {
                var current = box();
                if (html && current && html !== current.__lastHtml) {
                    current.__lastHtml = html;
                    swap(current, html);
                }
            })
            .catch(function () { /* try again next time */ })
            .then(next);
    }

    var start = box();
    if (start) {
        var every = parseInt(start.getAttribute("data-refresh-seconds"), 10);
        if (every > 0) {
            window.setTimeout(cycle, every * 1000);
        }
    }
}
