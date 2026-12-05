// Share buttons: button[data-share="absolute url"]. The system share sheet when the browser has one; otherwise the link is
// copied by core.js (the button gets data-copy, and core.js copies it and says so in #copy-status).
const buttons = document.querySelectorAll("[data-share]");
const canShare = typeof navigator.share === "function";

buttons.forEach((button) => {
    const url = button.getAttribute("data-share");
    if (!canShare) {
        button.setAttribute("data-copy", url);
        return;
    }
    button.addEventListener("click", (e) => {
        e.preventDefault();
        // Closing the share sheet rejects with AbortError; that is not a failure worth showing.
        navigator.share({ url }).catch(() => {});
    });
});
