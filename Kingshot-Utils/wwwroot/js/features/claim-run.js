// The gift claim, and the "Redeem now" notice on the gift codes page. The first submit disables its button and marks it busy, so a double tap cannot send the claim twice;
// a page restored from the back-forward cache gets its button back. While a claim run is active the card follows it:
// it asks /claims/run/{id} every data-poll-seconds, shows "Claiming... n of m", and when the run ends swaps in the
// fresh card from "/" (same-origin only) and moves focus to its result. After three failed requests in a row it stops
// and shows the card's Reload button. Without fetch, or without scripts, the page's retry-after reload does the job.
import { first } from "../shared/once.js";
import { multiplier } from "../shared/lowdata.js";

if (first("claim-run")) {
    var MAX_ERRORS = 3;
    var timer = null;
    var errors = 0;
    var refreshErrors = 0;

    function claimButton(form) {
        return form.querySelector('button[type="submit"]');
    }

    function guard(form) {
        if (form.dataset.kGuarded === "1") {
            return;
        }
        form.dataset.kGuarded = "1";
        form.addEventListener("submit", function (event) {
            var button = claimButton(form);
            if (!button) {
                return;
            }
            if (form.dataset.kSubmitted === "1") {
                event.preventDefault();
                return;
            }
            form.dataset.kSubmitted = "1";
            button.setAttribute("aria-busy", "true");
            button.disabled = true;
        });
    }

    // Bound on the form itself (not on document), so it does not compete with the page-wide submit handlers above.
    function guardForms(root) {
        Array.prototype.forEach.call(root.querySelectorAll('form[action="/home/claim"], form[action="/gift-codes/claim-all"]'), guard);
    }

    // The element following a run: the Home gift card, or the progress notice on the gift codes page.
    function activeCard() {
        var card = document.querySelector("[data-claim-run]");
        var status = card && card.getAttribute("data-claim-status");
        if (card && /^\d+$/.test(card.getAttribute("data-claim-run") || "") && (status === "queued" || status === "running")) {
            return card;
        }
        return null;
    }

    function pollDelay(card) {
        var seconds = parseInt(card.getAttribute("data-poll-seconds"), 10);
        return Math.min(Math.max(isNaN(seconds) ? 2 : seconds, 1), 30) * multiplier() * 1000;
    }

    function stop() {
        if (timer) {
            window.clearTimeout(timer);
            timer = null;
        }
    }

    function schedule(card) {
        stop();
        timer = window.setTimeout(poll, pollDelay(card));
    }

    function giveUp(card) {
        stop();
        var button = card.querySelector("[data-claim-reload]");
        if (button) {
            button.hidden = false;
            if (!button.dataset.kBound) {
                button.dataset.kBound = "1";
                button.addEventListener("click", function () {
                    window.location.reload();
                });
            }
        }
    }

    function showProgress(card, data) {
        var box = card.querySelector("[data-claim-progress]");
        var line = box && (box.tagName === "P" ? box : box.querySelector("p"));
        var template = box && box.getAttribute("data-progress-text");
        if (!line || !template || !data || !Array.isArray(data.codes)) {
            return;
        }
        var done = data.codes.filter(function (c) {
            return c && c.result !== null && c.result !== undefined;
        }).length;
        var text = template.replace("{0}", String(done)).replace("{1}", String(data.codes.length));
        if (line.textContent !== text) {
            line.textContent = text;
        }
    }

    // A failed status poll is tried again at the poll interval; after MAX_ERRORS in a row the script gives up.
    function failed(card) {
        errors += 1;
        if (errors >= MAX_ERRORS) {
            giveUp(card);
        } else {
            schedule(card);
        }
    }

    // The run ended (the status endpoint said so). The page is refreshed at most MAX_ERRORS times: a failed refresh counts
    // here and is not cleared by polling (polling has stopped), so a page that cannot be refreshed ends on the Reload button.
    function refreshFailed(card, runId) {
        refreshErrors += 1;
        if (refreshErrors >= MAX_ERRORS) {
            giveUp(card);
            return;
        }
        stop();
        timer = window.setTimeout(function () {
            timer = null;
            refreshCard(card, runId);
        }, pollDelay(card));
    }

    // A page that follows its run in its address (data-claim-done="reload") reloads; the Home card is replaced with the
    // server's own for it, read fresh from the network. A refreshed page that still shows this run as active, although the
    // status said it ended, is a stale page: it counts as a failed refresh and is not swapped in.
    function refreshCard(card, runId) {
        if (card.getAttribute("data-claim-done") === "reload") {
            window.location.reload();
            return;
        }
        fetch("/", { credentials: "same-origin", cache: "no-store", headers: { Accept: "text/html" } })
            .then(function (response) {
                if (!response.ok || new URL(response.url, window.location.href).origin !== window.location.origin) {
                    throw new Error("card");
                }
                return response.text();
            })
            .then(function (html) {
                var current = document.getElementById(card.id);
                if (!current) {
                    return;
                }
                var fresh = new DOMParser().parseFromString(html, "text/html").getElementById(card.id);
                var status = fresh && fresh.getAttribute("data-claim-status");
                if (!fresh || (fresh.getAttribute("data-claim-run") === runId && (status === "queued" || status === "running"))) {
                    throw new Error("card");
                }
                var next = document.importNode(fresh, true);
                current.replaceWith(next);
                guardForms(next);
                errors = 0;
                refreshErrors = 0;
                if (!activeCard() && typeof window.kResumeRetryAfter === "function") {
                    window.kResumeRetryAfter(); // another section may still be pending: its reload resumes
                }
                var result = next.querySelector('[role="status"]');
                if (result) {
                    result.setAttribute("tabindex", "-1");
                    result.focus({ preventScroll: true });
                }
                start();
            })
            .catch(function () {
                if (document.body.contains(card)) {
                    refreshFailed(card, runId);
                }
            });
    }

    function poll() {
        timer = null;
        var card = activeCard();
        if (!card) {
            return;
        }
        var runId = card.getAttribute("data-claim-run");
        fetch("/claims/run/" + runId, {
            credentials: "same-origin",
            cache: "no-store",
            headers: { Accept: "application/json" }
        })
            .then(function (response) {
                if (!response.ok) {
                    throw new Error("status");
                }
                return response.json();
            })
            .then(function (data) {
                if (!document.body.contains(card)) {
                    return; // the card was replaced or removed meanwhile
                }
                errors = 0;
                showProgress(card, data);
                if (data && (data.status === "queued" || data.status === "running")) {
                    schedule(card);
                } else {
                    refreshCard(card, runId);
                }
            })
            .catch(function () {
                if (document.body.contains(card)) {
                    failed(card);
                }
            });
    }

    function start() {
        stop();
        var card = activeCard();
        if (card && window.fetch && window.DOMParser) {
            schedule(card);
        }
    }

    if (document.querySelectorAll) {
        guardForms(document);
        start();
        // Content swapped in by a refresh or the fetching poller (the swap helper announces it with ks:swapped): the claim forms
        // are guarded again and a run shown in it is followed. The poller of the page it replaced is stopped first (its card is gone).
        document.addEventListener("ks:swapped", function (e) {
            guardForms(e.detail);
            errors = 0;
            refreshErrors = 0;
            start();
        });
    }

    window.addEventListener("pageshow", function (event) {
        if (!event.persisted) {
            return;
        }
        var forms = document.querySelectorAll('form[action="/home/claim"][data-k-submitted="1"], form[action="/gift-codes/claim-all"][data-k-submitted="1"]');
        Array.prototype.forEach.call(forms, function (form) {
            var button = claimButton(form);
            delete form.dataset.kSubmitted;
            if (button) {
                button.removeAttribute("aria-busy");
                button.disabled = false;
            }
        });
        // A page restored from the cache has lost its timers (and its run may have ended): start over.
        errors = 0;
        refreshErrors = 0;
        start();
    });
}
