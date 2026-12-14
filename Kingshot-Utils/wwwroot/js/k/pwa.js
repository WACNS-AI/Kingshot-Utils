// Service worker (S6-3) on every page; install and sign-out push cleanup load on demand.
if ("serviceWorker" in navigator)
    addEventListener("load", () => navigator.serviceWorker.register("/sw.js", { scope: "/" }).catch(() => {}));
addEventListener("beforeinstallprompt", (e) => {
    e.preventDefault();
    import("./pwa-install.js").then((m) => m.offerInstall(e));
});
addEventListener("submit", (e) => {
    const f = e.target;
    if (!/\/signout$/.test(f.action) || !("PushManager" in window)) return;
    e.preventDefault(); // a second click is held too
    f.dataset.p || ((f.dataset.p = 1), import("./pwa-signout.js").then((m) => m.signOut(f), () => f.submit()));
});
