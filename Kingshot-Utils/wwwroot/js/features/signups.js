// Sign-up hours are asked in UTC (the game's clock); each hour also shows the visitor's own time under it.
function utcHours(root) {
    Array.prototype.forEach.call(root.querySelectorAll("[data-utc-instant]"), (el) => {
        const local = new Date(el.getAttribute("data-utc-instant"));
        if (!local.getTimezoneOffset()) return;
        const h = local.getHours(), m = local.getMinutes();
        el.textContent = (h < 10 ? "0" : "") + h + (m ? ":" + (m < 10 ? "0" : "") + m : "");
    });
}

utcHours(document);
// Content swapped in by a refresh or the fetching poller.
document.addEventListener("ks:swapped", (e) => utcHours(e.detail));
