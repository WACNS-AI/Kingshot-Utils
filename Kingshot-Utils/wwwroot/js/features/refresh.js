// Refresh in place: form.data-status-form or form[data-refresh-form].
// The form posts to /refresh, which answers 303 to the same page with ?refreshed=<flag>. Instead of navigating, the
// POST runs in the background (fetch follows the redirect), and the page's <main> is replaced with the one from the
// answer, which already holds the fresh data and the result message. The address bar keeps its URL, so a reload does
// not show the message again. Any failure falls back to the browser's own navigation, so the button always works.
import { pollable } from "../shared/pending.js";
import { startPolling, stopPolling } from "../shared/poll.js";
import { swapMain } from "../shared/swap.js";
import { first } from "../shared/once.js";

// A page opened on a Refresh result that is still updating polls for it, as a fetching page does.

if (first("refresh")) {
    if (pollable(document)) {
        startPolling();
    }

    document.addEventListener("submit", (e) => {
        const form = e.target;
        if (!form || !form.classList || !(form.classList.contains("data-status-form") || form.hasAttribute("data-refresh-form")) || !window.fetch || !window.DOMParser) {
            return;
        }
        e.preventDefault();
        if (form.getAttribute("aria-busy") === "true") {
            return;
        }
        const button = form.querySelector("button[type=submit]");
        const label = button ? button.textContent : "";
        // The whole page content is busy too: assistive tech is told, and CSS shows the data blocks as placeholders.
        const page = document.getElementById("main");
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
        }).then((response) => {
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
            return response.text().then((html) => {
                // A page that wants to reload itself later (a retry-after meta) is navigated to, unless every notice that waits on it
                // is one the poller handles: this answer is the only one that still carries the "still updating" marker (a second GET
                // would not), so it is swapped in and the poller takes over. A page that cannot be swapped is navigated to as well.
                const swapped = swapMain(html, response.url, true);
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
                const result = document.getElementById("main").querySelector("[data-refresh-result]");
                if (result) {
                    result.setAttribute("tabindex", "-1");
                    result.focus({ preventScroll: true });
                }
            });
        }).catch(() => {
            restore();
            form.submit(); // HTMLFormElement.submit() does not fire "submit", so this is the plain post
        });
    });
}
