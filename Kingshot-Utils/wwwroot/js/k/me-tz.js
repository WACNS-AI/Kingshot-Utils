// Posts the browser's time zone once per session so a signed-in account has one (the server keeps a zone the person already chose).
const form = document.querySelector("[data-me-tz-form]");
try {
    if (form && !sessionStorage.getItem("ku.me.tz")) {
        const body = new URLSearchParams(new FormData(form));
        body.set("timeZone", Intl.DateTimeFormat().resolvedOptions().timeZone || "");
        sessionStorage.setItem("ku.me.tz", "1");
        fetch(form.action, { method: "POST", body, credentials: "same-origin", headers: { Accept: "application/json" } }).catch(() => sessionStorage.removeItem("ku.me.tz"));
    }
} catch {
    // Detection is best effort.
}
