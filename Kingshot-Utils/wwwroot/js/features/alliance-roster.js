// The alliance roster's selection bar: ticking members shows "{n} selected" with Compare and Clear. Compare opens the player compare with the
// ticked governor ids (at most data-max of them: past that the button is disabled and the limit note shows). Without script the table still
// works; only the checkboxes and the bar are inert. The pure part (selectionState) is exported for the script tests.
(function (root) {
    "use strict";

    // What the bar shows for a list of ticked ids and the compare limit. Compare needs two to max ids.
    function selectionState(ids, max, base) {
        var count = ids.length;
        var tooMany = max > 0 && count > max;
        var canCompare = count >= 2 && !tooMany;
        return {
            count: count,
            visible: count > 0,
            tooMany: tooMany,
            canCompare: canCompare,
            href: canCompare ? base + ids.map(encodeURIComponent).join(",") : base
        };
    }

    function ticked(section) {
        var out = [];
        var boxes = section.querySelectorAll("[data-pick]");
        for (var i = 0; i < boxes.length; i++) if (boxes[i].checked) out.push(boxes[i].getAttribute("data-pick"));
        return out;
    }

    function sync(section) {
        var bar = section.querySelector("[data-selbar]");
        if (!bar) return;
        var max = parseInt(bar.getAttribute("data-max"), 10) || 0;
        var state = selectionState(ticked(section), max, bar.getAttribute("data-compare") || "");
        bar.hidden = !state.visible;
        var count = bar.querySelector("[data-selbar-count]");
        if (count) count.textContent = String(state.count);
        var link = bar.querySelector("[data-selbar-compare]");
        if (link) {
            link.setAttribute("href", state.href);
            if (state.canCompare) link.removeAttribute("aria-disabled");
            else link.setAttribute("aria-disabled", "true");
        }
        var limit = bar.querySelector("[data-selbar-limit]");
        if (limit) limit.hidden = !state.tooMany;
    }

    function init(doc) {
        var sections = doc.querySelectorAll("[data-roster]");
        for (var i = 0; i < sections.length; i++) {
            (function (section) {
                section.addEventListener("change", function (e) {
                    if (e.target && e.target.matches && e.target.matches("[data-pick]")) sync(section);
                });
                section.addEventListener("click", function (e) {
                    var t = e.target;
                    if (!t || !t.closest) return;
                    var compare = t.closest("[data-selbar-compare]");
                    if (compare && compare.getAttribute("aria-disabled") === "true") {
                        e.preventDefault();
                        return;
                    }
                    if (t.closest("[data-selbar-clear]")) {
                        var boxes = section.querySelectorAll("[data-pick]");
                        for (var j = 0; j < boxes.length; j++) boxes[j].checked = false;
                        sync(section);
                    }
                });
                sync(section);
            })(sections[i]);
        }
    }

    var api = { selectionState: selectionState, init: init };
    if (typeof module !== "undefined" && module.exports) module.exports = api;
    if (root.document) init(root.document);
})(typeof window !== "undefined" ? window : globalThis);
