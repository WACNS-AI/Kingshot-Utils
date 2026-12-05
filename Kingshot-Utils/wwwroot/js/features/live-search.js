// Live search: a field with data-suggest-url shows stored matches under it while the visitor types, so results
// appear without pressing the button. The list is a combobox popup: arrows move, Enter opens, Escape closes.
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
    box.className = "suggest k-suggest";
    box.id = id;
    box.hidden = true;
    var status = document.createElement("p");
    status.className = "visually-hidden k-sr";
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
        if (active >= 0) {
            list[active].classList.remove("is-active");
            list[active].removeAttribute("aria-selected");
        }
        active = (active + step + list.length) % list.length;
        list[active].classList.add("is-active");
        list[active].setAttribute("aria-selected", "true");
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
