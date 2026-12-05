// Share buttons: button[data-share="absolute url"]. The system share sheet when the browser has one; otherwise the link is
// copied by core.js (the button gets data-copy, and core.js copies it and says so in #copy-status). When the share sheet
// fails for a reason other than the visitor closing it, the same copy is used instead.
const buttons = document.querySelectorAll("[data-share]");
const canShare = typeof navigator.share === "function";

buttons.forEach((button) => {
    const url = button.getAttribute("data-share");
    if (!canShare) {
        button.setAttribute("data-copy", url);
        return;
    }
    button.addEventListener("click", (e) => {
        // Once data-copy is set, the click belongs to core.js.
        if (button.hasAttribute("data-copy")) {
            return;
        }
        e.preventDefault();
        navigator.share({ url }).catch((error) => {
            // Closing the share sheet rejects with AbortError; that is not a failure.
            if (error && error.name === "AbortError") {
                return;
            }
            button.setAttribute("data-copy", url);
            button.click();
        });
    });
});
