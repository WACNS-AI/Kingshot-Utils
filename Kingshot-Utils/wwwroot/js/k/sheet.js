// Sheets: native <dialog class="k-sheet" data-k-sheet-dialog> (K/_Sheet, and the More sheet of the tab bar). A browser with invoker
// commands opens one from <button commandfor command="show-modal"> with no script; this file covers the rest and adds what is
// common to all: [data-k-sheet="ID"] opens the dialog with that id, a click on the backdrop closes it, and closing returns the
// focus to the button that opened it. Escape and the form method="dialog" close button are the browser's own.
const triggers = new WeakMap();

function open(dialog, trigger) {
    if (!dialog.open && dialog.showModal) {
        dialog.showModal();
    }
    triggers.set(dialog, trigger);
}

document.addEventListener("click", (e) => {
    const target = e.target;
    if (!target || !target.closest) {
        return;
    }
    const trigger = target.closest("[data-k-sheet]");
    if (trigger) {
        const dialog = document.getElementById(trigger.getAttribute("data-k-sheet"));
        if (dialog) {
            // Browsers with invoker commands have already opened it from the same click.
            open(dialog, trigger);
        }
        return;
    }
    // A click on the dialog element itself (not its content) is a click on the backdrop.
    if (target.matches("dialog[data-k-sheet-dialog][open]") && e.clientX !== undefined) {
        const r = target.getBoundingClientRect();
        if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) {
            target.close();
        }
    }
});

// Whatever closed it (Escape, the close button, the backdrop), the focus goes back to the button that opened it.
document.addEventListener(
    "close",
    (e) => {
        const dialog = e.target;
        const trigger = dialog && triggers.get(dialog);
        if (trigger && dialog.matches && dialog.matches("[data-k-sheet-dialog]")) {
            trigger.focus();
        }
    },
    true
);

// A link inside a sheet leaves the page: close it so a back-forward restore does not show it open.
window.addEventListener("pageshow", () => {
    document.querySelectorAll("dialog[data-k-sheet-dialog][open]").forEach((d) => d.close());
});
