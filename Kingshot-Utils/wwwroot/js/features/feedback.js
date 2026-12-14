// "Was this useful?" under verdict lines. Each prompt is a real form (two submit buttons, the antiforgery token, the page kind and the verdict
// kind); this script posts it with fetch so the page does not reload, says thanks, and remembers in this browser (localStorage "kc.feedback.v1",
// a map of prompt id to the day it was answered, UTC) that the prompt was answered today, so it stays hidden on a reload. The answer is
// soft: clearing the browser's data only shows the prompt again. Without fetch or storage the form still posts and redirects back.
import { first } from "../shared/once.js";

const KEY = "kc.feedback.v1";

function today() {
    return new Date().toISOString().slice(0, 10);
}

function read() {
    try {
        const raw = window.localStorage.getItem(KEY);
        const value = raw ? JSON.parse(raw) : {};
        return value && typeof value === "object" ? value : {};
    } catch {
        return {};
    }
}

function remember(id) {
    try {
        const map = read();
        const day = today();
        for (const name of Object.keys(map)) {
            if (map[name] !== day) {
                delete map[name]; // only today's answers are kept, so the value never grows
            }
        }
        map[id] = day;
        window.localStorage.setItem(KEY, JSON.stringify(map));
    } catch {
        // private mode or a full store: the prompt simply shows again next time
    }
}

// Wires the prompts in root (the page, or content a refresh swapped in): an answered prompt is hidden, the others post with fetch.
// A form is wired once (data-feedback-wired), so a second pass over the same content adds no second listener.
function wire(root) {
    if (!root || typeof root.querySelectorAll !== "function") {
        return;
    }
    const answered = read();
    const day = today();
    for (const form of root.querySelectorAll("form[data-verdict-feedback]")) {
        if (form.hasAttribute("data-feedback-wired")) {
            continue;
        }
        form.setAttribute("data-feedback-wired", "");
        const id = form.getAttribute("data-verdict-feedback");
        if (id && answered[id] === day) {
            form.hidden = true;
            continue;
        }
        if (!("fetch" in window) || !("FormData" in window)) {
            continue;
        }
        form.addEventListener("submit", (event) => {
            event.preventDefault();
            const submitter = event.submitter;
            const body = new FormData(form);
            if (submitter && submitter.name) {
                body.set(submitter.name, submitter.value);
            }
            const status = form.querySelector("[data-feedback-status]");
            const say = (text) => {
                if (status) {
                    status.textContent = text ?? "";
                }
            };
            const buttons = form.querySelectorAll("button");
            buttons.forEach((b) => { b.disabled = true; });
            fetch(form.action, {
                method: "POST",
                body,
                credentials: "same-origin",
                headers: { "X-Requested-With": "fetch" },
            }).then(
                (response) => {
                    // Only the 204 the controller sends counts as a saved vote. A gate page (sign in, link, verify) answers 200, often after a
                    // redirect, and stores nothing: that is not a vote, so the prompt stays and says it failed.
                    if (response.status === 204 && !response.redirected) {
                        if (id) {
                            remember(id);
                        }
                        buttons.forEach((b) => { b.hidden = true; });
                        form.querySelector("[data-feedback-prompt]")?.setAttribute("hidden", "");
                        say(status?.getAttribute("data-thanks"));
                    } else {
                        buttons.forEach((b) => { b.disabled = false; });
                        say(status?.getAttribute("data-failed"));
                    }
                },
                () => {
                    buttons.forEach((b) => { b.disabled = false; });
                    say(status?.getAttribute("data-failed"));
                },
            );
        });
    }
}

if (first("feedback")) {
    wire(document);
    // A data refresh replaces #main and announces it (shared/swap.js); the prompts that came in are wired the same way.
    document.addEventListener("ks:swapped", (event) => wire(event.detail));
}
