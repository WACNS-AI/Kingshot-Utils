// The "This device" card of the Notifications page (S6-4): reads the browser's own push state and turns alerts on or off.
// The page is server rendered with every state hidden; this script shows the one that is true. Without a script the card says "checking".
const card = document.querySelector("[data-push-card]");

function msg(name) {
    const el = card.querySelector(`[data-push-msg="${name}"]`);
    return el ? el.textContent.trim() : "";
}

function show(state) {
    for (const el of card.querySelectorAll("[data-push-state]")) el.hidden = el.dataset.pushState !== state;
    const status = card.querySelector("[data-push-status]");
    if (status) status.hidden = true;
}

function say(text) {
    const status = card.querySelector("[data-push-status]");
    if (!status) return;
    status.hidden = false;
    status.textContent = text;
}

function token() {
    const input = card.querySelector('input[name="__RequestVerificationToken"]');
    return input ? input.value : "";
}

function post(url, body) {
    return fetch(url, {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json", RequestVerificationToken: token() },
        body: JSON.stringify(body || {}),
    });
}

function keyBytes(base64Url) {
    const padded = (base64Url + "=".repeat((4 - (base64Url.length % 4)) % 4)).replace(/-/g, "+").replace(/_/g, "/");
    return Uint8Array.from(atob(padded), (c) => c.charCodeAt(0));
}

function sameKey(sub, publicKey) {
    const have = sub.options && sub.options.applicationServerKey ? new Uint8Array(sub.options.applicationServerKey) : null;
    if (!have) return true; // the browser does not say; keep the subscription
    const want = keyBytes(publicKey);
    return have.length === want.length && have.every((b, i) => b === want[i]);
}

function isIos() {
    return /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
}

function isInstalled() {
    return window.navigator.standalone === true || (window.matchMedia && window.matchMedia("(display-mode: standalone)").matches);
}

async function workerReady() {
    const timeout = new Promise((resolve) => setTimeout(() => resolve(null), 4000));
    return Promise.race([navigator.serviceWorker.ready, timeout]);
}

async function subscribe(registration, publicKey) {
    const sub = await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: keyBytes(publicKey) });
    const response = await post(card.dataset.pushSubscribe, sub.toJSON());
    if (!response.ok) {
        await sub.unsubscribe().catch(() => {});
        throw new Error("subscribe failed");
    }
}

function done() {
    // The device list is server rendered: reload to show it.
    location.assign("/notifications/settings?saved=true");
}

async function run() {
    const supported = "serviceWorker" in navigator && "PushManager" in window && "Notification" in window;
    if (isIos() && !isInstalled()) return show("ios");
    if (!supported) return show("unsupported");

    let config;
    try {
        const response = await fetch(card.dataset.pushConfig, { credentials: "same-origin", headers: { Accept: "application/json" } });
        config = response.ok ? await response.json() : null;
    } catch {
        config = null;
    }
    if (!config || !config.enabled || !config.publicKey) return show("site-off");

    const registration = await workerReady();
    if (!registration) return show("unsupported");
    if (Notification.permission === "denied") return show("blocked");

    let sub = await registration.pushManager.getSubscription();
    let refused = false;
    if (sub && Notification.permission === "granted") {
        try {
            if (!sameKey(sub, config.publicKey)) {
                // The owner made new keys: subscribe again silently (the permission is still granted). The old device row goes
                // first, so it does not linger as a stale device beside the new one.
                const oldEndpoint = sub.endpoint;
                await sub.unsubscribe();
                await post(card.dataset.pushUnsubscribe, { endpoint: oldEndpoint }).catch(() => {});
                await subscribe(registration, config.publicKey);
            } else {
                // On every visit, tell the server about this device in case it lost the row. This also hands the device to the account
                // that is signed in now (a shared phone), so no per-tab marker is kept: one would outlive a sign-out.
                const response = await post(card.dataset.pushSubscribe, sub.toJSON());
                // 429 only means the visit budget is used up (the row is most likely there). Any other refusal means no device is stored.
                if (!response.ok && response.status !== 429) throw new Error("subscribe refused");
            }
            return show("on");
        } catch {
            sub = null;
            refused = true;
        }
    }

    show("ask");
    if (refused) say(msg("failed"));
    const turnOn = card.querySelector("[data-push-turn-on]");
    const explain = card.querySelector("[data-push-explain]");
    turnOn.addEventListener("click", () => {
        // Our own sheet first; the browser's permission prompt only after "Continue".
        turnOn.hidden = true;
        explain.hidden = false;
    });
    card.querySelector("[data-push-continue]").addEventListener("click", async () => {
        say(msg("working"));
        try {
            const permission = await Notification.requestPermission();
            if (permission === "denied") return show("blocked");
            if (permission !== "granted") return show("ask");
            await subscribe(registration, config.publicKey);
            done();
        } catch {
            show("ask");
            say(msg("failed"));
        }
    });
}

function wireOn() {
    card.querySelector("[data-push-test-btn]").addEventListener("click", async () => {
        say(msg("working"));
        try {
            const response = await post(card.dataset.pushTest);
            if (response.status === 429) return say(msg("testWait"));
            const result = response.ok ? await response.json() : null;
            say(result && result.ok ? msg("testSent") : msg("testNone"));
        } catch {
            say(msg("testNone"));
        }
    });
    card.querySelector("[data-push-turn-off]").addEventListener("click", async () => {
        say(msg("working"));
        try {
            const registration = await navigator.serviceWorker.ready;
            const sub = await registration.pushManager.getSubscription();
            if (sub) {
                const endpoint = sub.endpoint;
                await sub.unsubscribe();
                await post(card.dataset.pushUnsubscribe, { endpoint });
            }
            done();
        } catch {
            say(msg("failed"));
        }
    });
}

if (card) {
    wireOn();
    run().catch(() => show("unsupported"));
}
