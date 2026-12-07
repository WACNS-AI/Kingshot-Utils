// Me: the device hint and the browser's time zone.
// Device hint: a governor ID (never a name) is kept in localStorage["ku.me.governor"] and only used to prefill forms with
// data-me-field="governorId" and to offer "Save it to your account?" on the account page. The server never receives it before a
// form is submitted. With the owner's switch off (data-hint="off" on [data-me-config]) the key is removed and nothing is read.
// Time zone: once per browser session a signed-in visitor posts Intl's zone to /me/locale with ifEmpty, so a zone the person
// already chose is never replaced.
const KEY = "ku.me.governor";
const config = document.querySelector("[data-me-config]");
const hintOn = !!config && config.dataset.hint === "on";

function read() {
    try {
        const value = window.localStorage.getItem(KEY);
        return value && /^\d{1,20}$/.test(value) ? value : null;
    } catch {
        return null;
    }
}

function write(value) {
    try {
        window.localStorage.setItem(KEY, value);
    } catch {
        // Storage may be blocked; the hint is a convenience only.
    }
}

function forget() {
    try {
        window.localStorage.removeItem(KEY);
    } catch {
        // nothing to do
    }
}

function initHint() {
    if (!hintOn) {
        forget();
        document.querySelectorAll("[data-me-hint-banner]").forEach((el) => (el.hidden = true));
        return;
    }
    const hint = read();

    if (hint) {
        for (const input of document.querySelectorAll('[data-me-field="governorId"]')) {
            if (input instanceof HTMLInputElement && input.value.trim() === "") {
                input.value = hint;
            }
        }
    }

    // A successful submit writes the same ID the person just typed.
    document.addEventListener("submit", (event) => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement)) {
            return;
        }
        const field = form.querySelector('[data-me-field="governorId"]');
        const value = field instanceof HTMLInputElement ? field.value.trim() : "";
        if (/^\d{1,20}$/.test(value)) {
            write(value);
        }
    });

    for (const banner of document.querySelectorAll("[data-me-hint-banner]")) {
        if (!hint) {
            continue;
        }
        const text = banner.querySelector("[data-me-hint-text]");
        if (text) {
            text.textContent = (text.getAttribute("data-template") || "{0}").replace("{0}", hint);
        }
        const id = banner.querySelector('input[name="governorId"]');
        if (id instanceof HTMLInputElement) {
            id.value = hint;
        }
        banner.hidden = false;
    }
}

function initForget() {
    for (const button of document.querySelectorAll("[data-me-hint-clear], [data-me-hint-forget]")) {
        button.addEventListener("click", (event) => {
            forget();
            const banner = button.closest("[data-me-hint-banner]");
            if (banner) {
                event.preventDefault();
                banner.hidden = true;
            }
            const done = button.getAttribute("data-done-text");
            if (done) {
                button.textContent = done;
                button.setAttribute("disabled", "disabled");
            }
        });
    }
}

function initZone() {
    const form = document.querySelector("[data-me-tz-form]");
    if (!(form instanceof HTMLFormElement)) {
        return;
    }
    try {
        if (window.sessionStorage.getItem("ku.me.tz")) {
            return;
        }
        const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
        if (!zone) {
            return;
        }
        const body = new URLSearchParams(new FormData(form));
        body.set("timeZone", zone);
        window.sessionStorage.setItem("ku.me.tz", "1");
        fetch(form.action, {
            method: "POST",
            body,
            credentials: "same-origin",
            headers: { "Content-Type": "application/x-www-form-urlencoded", Accept: "application/json" },
        }).catch(() => window.sessionStorage.removeItem("ku.me.tz"));
    } catch {
        // Detection is best effort.
    }
}

initHint();
initForget();
initZone();
