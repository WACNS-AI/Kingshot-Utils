// The failed state of a copy button. js/k/core.js copies and marks a button data-copied; when the copy does not work it only
// speaks the result through #copy-status. This marks the button that was pressed data-copy-failed for two seconds when that text
// is the failure text, so the button shows it too.
const region = document.getElementById("copy-status");
let pressed = null;

document.addEventListener(
    "click",
    (e) => {
        pressed = e.target && e.target.closest ? e.target.closest("[data-copy]") : null;
    },
    true
);

if (region) {
    new MutationObserver(() => {
        const failed = region.getAttribute("data-copy-failed");
        if (pressed && failed && region.textContent === failed) {
            const button = pressed;
            button.setAttribute("data-copy-failed", "");
            setTimeout(() => button.removeAttribute("data-copy-failed"), 2000);
        }
    }).observe(region, { childList: true, characterData: true, subtree: true });
}
