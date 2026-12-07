// Service worker registration (S6-3), the only part every page loads. The install prompt logic (pwa-install.js) is fetched only
// when the browser fires beforeinstallprompt, and the browser's own install bar is held back (the footer link asks instead).
if ("serviceWorker" in navigator)
    addEventListener("load", () => navigator.serviceWorker.register("/sw.js", { scope: "/" }).catch(() => {}));
addEventListener("beforeinstallprompt", (e) => {
    e.preventDefault();
    import("./pwa-install.js").then((m) => m.offerInstall(e));
});
