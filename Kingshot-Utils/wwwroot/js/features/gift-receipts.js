// "Claimed for you": when the panel scrolls into view, tell the server the receipts were seen (POST /gift-codes/receipts/seen,
// the same form the "Mark as seen" button submits, so the antiforgery token comes with it). The badges stay on this page view and
// are gone on the next one. Without IntersectionObserver or fetch the button does the job.
import { first } from "../shared/once.js";

if (first("gift-receipts")) {
    var form = document.querySelector("form[data-receipts-seen]");
    var panel = document.querySelector("[data-gift-receipts]");
    if (form && panel && "IntersectionObserver" in window && "fetch" in window) {
        var observer = new IntersectionObserver(function (entries) {
            if (!entries.some(function (e) { return e.isIntersecting; })) {
                return;
            }
            observer.disconnect();
            fetch(form.action, {
                method: "POST",
                body: new FormData(form),
                credentials: "same-origin",
                headers: { "X-Requested-With": "fetch" },
            }).then(function (response) {
                if (response.ok) {
                    form.hidden = true;
                }
            }, function () {});
        });
        observer.observe(panel);
    }
}
