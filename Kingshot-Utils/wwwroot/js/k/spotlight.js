// Spotlight search: the dialog #k-spotlight (Views/Shared/K/_LayoutHookSpotlight). Opens from [data-k-spotlight-open] (links to the
// /search page, so without this script they still work), from "/" when no field has the focus, and from Ctrl/Cmd+K. While the
// visitor types it fetches the HTML fragment of /search/suggest and shows it as the options of a combobox (aria-activedescendant,
// arrows, Enter, Escape). Closing returns the focus to where it was.
const dialog = document.getElementById("k-spotlight");
const form = dialog && dialog.querySelector("[data-spot-form]");
const input = dialog && dialog.querySelector("[data-spot-input]");
const results = dialog && dialog.querySelector("[data-spot-results]");
const list = dialog && dialog.querySelector("[data-spot-list]");
const hint = dialog && dialog.querySelector("[data-spot-hint]");
const status = dialog && dialog.querySelector("[data-spot-status]");

if (dialog && form && input && results && list && hint && typeof dialog.showModal === "function") {
    const suggestUrl = form.getAttribute("data-suggest-url");
    const idleHint = hint.getAttribute("data-idle") || hint.textContent;
    const min = Math.max(1, Number(form.getAttribute("data-min")) || 1);
    const delay = 150;
    let opener = null;
    let timer = 0;
    let controller = null;
    let sequence = 0;

    const options = () => Array.from(list.querySelectorAll('[role="option"]'));
    const active = () => list.querySelector('[role="option"][aria-selected="true"]');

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

    // Shows a list of options (groupsHtml) or, with none, a hint line. The listbox element itself never goes away.
    function show(groupsHtml, count, hintText, message) {
        list.innerHTML = count > 0 ? groupsHtml : "";
        list.hidden = count === 0;
        hint.hidden = count > 0;
        hint.textContent = hintText || "";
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
        show("", 0, idleHint, "");
    }

    async function search() {
        const text = input.value.trim();
        // A kingdom number (1 to 9 included) is searchable at any length, as the server allows; other text waits for the minimum.
        if (!text || (text.length < min && !/^[1-9][0-9]*$/.test(text))) {
            // Below the setting nothing is asked of the server; the idle hint stays.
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
                // A busy (429) or failed answer is not a result: old options are cleared and the form still submits to the full page.
                show("", 0, idleHint, "");
                return;
            }
            const count = Number(fragment.getAttribute("data-spot-count")) || 0;
            const note = fragment.querySelector(".k-spot-hint");
            show(count > 0 ? fragment.innerHTML : "", count, note ? note.textContent : "", fragment.getAttribute("data-spot-status"));
        } catch (e) {
            if (e && e.name === "AbortError") {
                return;
            }
            show("", 0, idleHint, "");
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
