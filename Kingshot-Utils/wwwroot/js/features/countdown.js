// Countdowns: <time data-countdown datetime="..."> -> "HH:MM:SS" until then.
// Hours run past 24 ("51:03:12") so the text needs no words. A daily-reset countdown
// (inside [data-calendar-reset]) rolls over to the next day when it reaches zero.
import { first } from "../shared/once.js";

if (first("countdown")) {
    const pad = (n) => (n < 10 ? "0" : "") + n;

    function update() {
        const now = Date.now();
        // Looked up on every tick so a countdown swapped in by an in-place refresh is picked up too.
        document.querySelectorAll("time[data-countdown][datetime]").forEach((el) => {
            let until = new Date(el.getAttribute("datetime")).getTime();
            if (isNaN(until)) {
                return;
            }
            if (until <= now && el.closest("[data-calendar-reset]")) {
                until += Math.ceil((now - until + 1) / 86400000) * 86400000;
                el.setAttribute("datetime", new Date(until).toISOString());
            }
            const left = Math.max(0, Math.floor((until - now) / 1000));
            el.textContent = pad(Math.floor(left / 3600)) + ":" + pad(Math.floor(left / 60) % 60) + ":" + pad(left % 60);
        });
    }

    update();
    setInterval(update, 1000);
}
