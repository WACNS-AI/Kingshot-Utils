// Shell behaviour: header clocks, local-time conversion, retry-after reload, language auto-submit.
(function () {
    "use strict";

    var lang = document.documentElement.lang || undefined;
    // Latin digits everywhere, matching the numbers the server renders.
    var digits = { numberingSystem: "latn" };

    function fmt(options) {
        try {
            return new Intl.DateTimeFormat(lang, Object.assign({}, digits, options));
        } catch (e) {
            return new Intl.DateTimeFormat(undefined, options);
        }
    }

    // --- Clocks -----------------------------------------------------------------
    var utcEl = document.getElementById("utc-clock");
    var localEl = document.getElementById("local-clock");
    var utcFmt = fmt({ hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone: "UTC" });
    var localFmt = fmt({ hour: "2-digit", minute: "2-digit", hourCycle: "h23" });
    var localDiffers = new Date().getTimezoneOffset() !== 0;

    if (localEl && localDiffers) {
        localEl.parentElement.hidden = false;
    }

    function tick() {
        var now = new Date();
        if (utcEl) {
            utcEl.textContent = utcFmt.format(now);
        }
        if (localEl && localDiffers) {
            localEl.textContent = localFmt.format(now);
        }
    }

    if (utcEl || localEl) {
        tick();
        setInterval(tick, 1000);
    }

    // --- <time data-local datetime="..."> -> viewer's local time -------------------
    // data-local="date" shows the date only, "time" the time only, anything else both.
    var localFormats = {
        date: fmt({ day: "numeric", month: "short" }),
        time: fmt({ hour: "2-digit", minute: "2-digit" }),
        both: fmt({ weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" })
    };
    var utcTitle = fmt({ dateStyle: "medium", timeStyle: "short", timeZone: "UTC" });

    document.querySelectorAll("time[data-local][datetime]").forEach(function (el) {
        var when = new Date(el.getAttribute("datetime"));
        if (isNaN(when.getTime())) {
            return;
        }
        var mode = el.getAttribute("data-local");
        var f = localFormats[mode] || localFormats.both;
        el.textContent = f.format(when);
        if (!el.title) {
            el.title = utcTitle.format(when) + " UTC";
        }
    });

    // --- <meta name="retry-after" content="N"> -> reload after N seconds ----------
    var retry = document.querySelector('meta[name="retry-after"]');
    if (retry) {
        var seconds = parseInt(retry.getAttribute("content"), 10);
        if (!isNaN(seconds)) {
            seconds = Math.min(Math.max(seconds, 1), 300);
            setTimeout(function () { window.location.reload(); }, seconds * 1000);
        }
    }

    // --- Selects that submit their form on change (language switch) --------------
    document.querySelectorAll("select[data-autosubmit]").forEach(function (select) {
        select.addEventListener("change", function () {
            var form = select.form;
            if (!form) {
                return;
            }
            if (form.requestSubmit) {
                form.requestSubmit();
            } else {
                form.submit();
            }
        });
    });
})();
