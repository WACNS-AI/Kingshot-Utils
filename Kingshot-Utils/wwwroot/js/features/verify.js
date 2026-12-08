// The rename check (/account/verify): after "Check now" is pressed, repeat the check every few seconds without a reload.
// The form works without this script (it posts and the page comes back with the answer); this only saves the reloads.
import { first } from "../shared/once.js";

if (first("verify")) {
    const form = document.querySelector("[data-verify-form]");
    const status = document.querySelector("[data-verify-status]");
    const button = form && form.querySelector("[data-verify-check]");
    if (form && status && button) {
        const poll = (Number(form.dataset.poll) || 20) * 1000;
        const max = Number(form.dataset.max) || 6;
        const template = form.dataset.checking || "{0} / {1}";
        let busy = false;

        const say = (text) => {
            status.textContent = text;
        };

        const run = async () => {
            if (busy) {
                return;
            }
            busy = true;
            button.disabled = true;
            say(template.replace("{0}", String(Number(form.dataset.checks) + 1)).replace("{1}", String(max)));
            try {
                const res = await fetch(form.action, {
                    method: "POST",
                    body: new FormData(form),
                    headers: { Accept: "application/json" },
                    credentials: "same-origin",
                });
                if (!res.ok) {
                    throw new Error(String(res.status));
                }
                const m = await res.json();
                say(m.text);
                form.dataset.checks = String(m.checks);
                if (m.kind === "ok") {
                    window.setTimeout(() => window.location.reload(), 1500);
                    return;
                }
                if (!m.done && m.checks < max) {
                    button.disabled = false;
                    busy = false;
                    window.setTimeout(run, Math.max(poll, (m.retrySeconds || 0) * 1000));
                    return;
                }
            } catch {
                // A network error ends the automatic checks; the button still works.
                button.disabled = false;
            }
            busy = false;
        };

        form.addEventListener("submit", (e) => {
            e.preventDefault();
            run();
        });
    }
}
