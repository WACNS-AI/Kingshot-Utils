// Install support (S6-3). Registers the service worker (/sw.js, which keeps only static files and the offline page), keeps the
// browser's "install" offer for later and shows the "Install app" link only while that offer exists. It never shows a banner on its
// own: the link is the footer one (and any element marked data-pwa-install, for example the Notifications page).
// A page that wants the offer in code listens for "kpwa:installable" / "kpwa:installed" on window and calls window.kPwa.install().
let offer = null;

function toggle(on) {
    for (const el of document.querySelectorAll("[data-pwa-install]")) {
        el.hidden = !on;
    }
}

async function install() {
    if (!offer) return "unavailable";
    const prompt = offer;
    offer = null; // the browser allows each offer once
    toggle(false);
    prompt.prompt();
    const choice = await prompt.userChoice;
    return choice && choice.outcome ? choice.outcome : "dismissed";
}

window.kPwa = { canInstall: () => offer !== null, install };

window.addEventListener("beforeinstallprompt", (event) => {
    event.preventDefault(); // no automatic mini-bar: the visitor asks through the link
    offer = event;
    toggle(true);
    window.dispatchEvent(new CustomEvent("kpwa:installable"));
});

window.addEventListener("appinstalled", () => {
    offer = null;
    toggle(false);
    window.dispatchEvent(new CustomEvent("kpwa:installed"));
});

document.addEventListener("click", (event) => {
    const link = event.target instanceof Element ? event.target.closest("[data-pwa-install-link], button[data-pwa-install]") : null;
    if (!link) return;
    event.preventDefault();
    install();
});

if ("serviceWorker" in navigator) {
    // After load, so registering never competes with the page for the network.
    const register = () => navigator.serviceWorker.register("/sw.js", { scope: "/" }).catch(() => {});
    if (document.readyState === "complete") register();
    else window.addEventListener("load", register);
}
