// Spotlight search: the dialog #k-spotlight (Views/Shared/K/_LayoutHookSpotlight). Opens from [data-k-spotlight-open] (links to the
// /search page, so without this script they still work), from "/" when no field has the focus, and from Ctrl/Cmd+K. While the
// visitor types it fetches the HTML fragment of /search/suggest and shows it as the options of a combobox (aria-activedescendant,
// arrows, Enter, Escape). Closing returns the focus to where it was.
const dialog = document.getElementById("k-spotlight");
const form = dialog && dialog.querySelector("[data-spot-form]");
const input = dialog && dialog.querySelector("[data-spot-input]");
const results = dialog && dialog.querySelector("[data-spot-results]");
const status = dialog && dialog.querySelector("[data-spot-status]");

if (dialog && form && input && results && typeof dialog.showModal === "function") {
    const suggestUrl = form.getAttribute("data-suggest-url");
    const idleHtml = results.innerHTML;
    const delay = 150;
    let opener = null;
    let timer = 0;
    let controller = null;
    let sequence = 0;

    const options = () => Array.from(results.querySelectorAll('[role="option"]'));
    const active = () => results.querySelector('[role="option"][aria-selected="true"]');

    function setActive(option) {
        const previous = active();
        if (previous) {
            previous.setAttribute("aria-selected", "false");
        }
        if (option) {
            option.setAttribute("aria-selected", "true");
            input.setAttribute("aria-activedescendant", option.id);
            option.scrollIntoView({ block: "nearest" });
        } else {
            input.removeAttribute("aria-activedescendant");
        }
    }

    function show(html, count, message) {
        results.innerHTML = html;
        setActive(null);
        input.setAttribute("aria-expanded", count > 0 ? "true" : "false");
        if (status) {
            status.textContent = message || "";
        }
    }

    function reset() {
        clearTimeout(timer);
        if (controller) {
            controller.abort();
        }
        sequence += 1;
        show(idleHtml, 0, "");
    }

    async function search() {
        const text = input.value.trim();
        if (!text) {
            reset();
            return;
        }
        if (controller) {
            controller.abort();
        }
        controller = new AbortController();
        const mine = ++sequence;
        try {
            const res = await fetch(suggestUrl + "?q=" + encodeURIComponent(text), {
                headers: { "X-Requested-With": "fetch" },
                signal: controller.signal,
                credentials: "same-origin"
            });
            const body = await res.text();
            if (mine !== sequence) {
                return;
            }
            const holder = document.createElement("template");
            holder.innerHTML = body;
            const fragment = holder.content.querySelector("[data-spot-fragment]");
            if (!res.ok || !fragment) {
                // A busy or failed answer is not a result: the form still submits to the full page.
                return;
            }
            show(fragment.outerHTML, Number(fragment.getAttribute("data-spot-count")) || 0, fragment.getAttribute("data-spot-status"));
        } catch (e) {
            // Aborted by a newer keystroke, or offline: nothing to show.
        }
    }

    function open(from) {
        if (dialog.open) {
            return;
        }
        opener = from || document.activeElement;
        dialog.showModal();
        input.focus();
        input.select();
    }

    document.addEventListener("click", (e) => {
        const trigger = e.target && e.target.closest && e.target.closest("[data-k-spotlight-open]");
        if (trigger) {
            // A modified click (new tab) keeps its normal meaning: the link goes to the search page.
            if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) {
                return;
            }
            e.preventDefault();
            open(trigger);
            return;
        }
        if (e.target === dialog) {
            const r = dialog.getBoundingClientRect();
            if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) {
                dialog.close();
            }
        }
    });

    function inField(el) {
        return !!el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));
    }

    document.addEventListener("keydown", (e) => {
        if (e.defaultPrevented || e.isComposing) {
            return;
        }
        const k = e.key;
        if ((k === "k" || k === "K") && (e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey) {
            e.preventDefault();
            if (dialog.open) {
                input.focus();
                input.select();
            } else {
                open();
            }
        } else if (k === "/" && !e.ctrlKey && !e.metaKey && !e.altKey && !dialog.open && !inField(document.activeElement)) {
            e.preventDefault();
            open();
        }
    });

    input.addEventListener("input", () => {
        clearTimeout(timer);
        timer = setTimeout(search, delay);
    });

    input.addEventListener("keydown", (e) => {
        if (e.isComposing) {
            return;
        }
        const list = options();
        if (e.key === "ArrowDown" || e.key === "ArrowUp") {
            if (list.length === 0) {
                return;
            }
            e.preventDefault();
            const at = list.indexOf(active());
            const next = e.key === "ArrowDown" ? (at + 1) % list.length : (at <= 0 ? list.length : at) - 1;
            setActive(list[next]);
        } else if (e.key === "Enter") {
            const current = active();
            if (current) {
                e.preventDefault();
                window.location.assign(current.href);
            }
            // With nothing chosen the form submits to the full search page.
        }
    });

    dialog.addEventListener("click", (e) => {
        if (e.target.closest && e.target.closest("[data-spot-close]")) {
            dialog.close();
        }
    });

    dialog.addEventListener("close", () => {
        clearTimeout(timer);
        if (controller) {
            controller.abort();
        }
        const back = opener;
        opener = null;
        if (back && back.isConnected && back.focus) {
            back.focus();
        }
    });

    // A back-forward restore must not show the dialog open over the page it left.
    window.addEventListener("pageshow", () => {
        if (dialog.open) {
            dialog.close();
        }
    });
}
