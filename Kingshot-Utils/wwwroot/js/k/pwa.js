// Service worker registration (S6-3), the only part every page loads. The install prompt logic (pwa-install.js) is fetched only
// when the browser fires beforeinstallprompt, and the browser's own install bar is held back (the footer link asks instead).
if ("serviceWorker" in navigator)
    addEventListener("load", () => navigator.serviceWorker.register("/sw.js", { scope: "/" }).catch(() => {}));
addEventListener("beforeinstallprompt", (e) => {
    e.preventDefault();
    import("./pwa-install.js").then((m) => m.offerInstall(e));
});
// Signing out takes this browser's push endpoint along, so the server drops the device and the old account's alerts stop here.
addEventListener("submit", async (e) => {
    const form = e.target;
    if (!form || form.tagName !== "FORM" || !(form.getAttribute("action") || "").endsWith("/signout") || form.dataset.pushChecked) return;
    if (!("serviceWorker" in navigator) || !("PushManager" in window)) return;
    e.preventDefault();
    form.dataset.pushChecked = "1";
    try {
        const wait = new Promise((resolve) => setTimeout(() => resolve(null), 1500));
        const registration = await Promise.race([navigator.serviceWorker.getRegistration(), wait]);
        const sub = registration ? await Promise.race([registration.pushManager.getSubscription(), wait]) : null;
        if (sub) {
            const input = document.createElement("input");
            input.type = "hidden";
            input.name = "pushEndpoint";
            input.value = sub.endpoint;
            form.appendChild(input);
        }
    } catch {}
    form.submit();
});
