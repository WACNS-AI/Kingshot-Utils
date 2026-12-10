// Web push handlers of the service worker (S6-4). Loaded by the generated worker (/sw.js) with importScripts, so it runs in the
// worker scope. It only shows, opens and renews; it never caches anything and has no fetch handler, so pages and personal answers
// stay network only (see sw.template.js).
(() => {
    const GENERIC = {
        en: { title: "Kingdom Command", body: "You have a new alert" },
        ar: { title: "Kingdom Command", body: "لديك تنبيه جديد" },
    };

    function generic() {
        const lang = String((self.navigator && self.navigator.language) || "en").slice(0, 2).toLowerCase();
        return GENERIC[lang] || GENERIC.en;
    }

    // The site-relative address of the alert; anything else opens the home page.
    function safePath(path) {
        if (typeof path !== "string" || path[0] !== "/" || path.startsWith("//") || path.includes("\\")) return "/";
        return path;
    }

    self.addEventListener("push", (event) => {
        let data = {};
        try {
            data = event.data ? event.data.json() : {};
        } catch {
            data = {};
        }
        const fallback = generic();
        const options = {
            body: data.body || fallback.body,
            icon: data.icon || "/img/k/icon-192.png",
            badge: data.badge || "/img/k/icon-192.png",
            lang: data.lang || undefined,
            dir: data.dir === "rtl" ? "rtl" : "ltr",
            data: { url: safePath(data.url) },
        };
        // A repeat of the same alert (same tag) replaces the older banner instead of stacking.
        if (data.tag) {
            options.tag = String(data.tag);
            options.renotify = true;
        }
        if (typeof data.ts === "number") options.timestamp = data.ts;
        event.waitUntil(self.registration.showNotification(data.title || fallback.title, options));
    });

    self.addEventListener("notificationclick", (event) => {
        event.notification.close();
        const target = new URL(safePath(event.notification.data && event.notification.data.url), self.location.origin).href;
        event.waitUntil(
            self.clients.matchAll({ type: "window", includeUncontrolled: true }).then((windows) => {
                // Focus a window that is already on the page; otherwise open it.
                const open = windows.find((w) => w.url === target && "focus" in w);
                if (open) return open.focus();
                return self.clients.openWindow ? self.clients.openWindow(target) : undefined;
            })
        );
    });

    // The browser replaced the subscription. The worker has no page and no antiforgery token, so it does not call "subscribe": it
    // posts the new subscription with the old endpoint, which is a secret only this browser knows (cookies are not sent).
    self.addEventListener("pushsubscriptionchange", (event) => {
        event.waitUntil(
            (async () => {
                const old = event.oldSubscription;
                let next = event.newSubscription;
                if (!next && old && old.options) next = await self.registration.pushManager.subscribe(old.options);
                if (!old || !next) return;
                await fetch("/notifications/push/renew", {
                    method: "POST",
                    credentials: "omit",
                    headers: { "Content-Type": "application/json" },
                    body: JSON.stringify({ oldEndpoint: old.endpoint, subscription: next.toJSON() }),
                });
            })().catch(() => {})
        );
    });
})();
