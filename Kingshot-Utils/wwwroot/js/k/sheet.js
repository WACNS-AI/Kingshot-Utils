// Sheets: native <dialog class="k-sheet" data-k-sheet-dialog> (K/_Sheet, and the More sheet of the tab bar). The trigger is a link,
// <a href="#ID" data-k-sheet="ID">: without scripts the :target rule of 43-sheet.css shows the dialog (any browser). This file turns
// the click into showModal() (focus trap, Escape, backdrop) and adds what is common to all: a click on the backdrop or on
// [data-k-sheet-close] closes it, and closing returns the focus to the link that opened it. Escape is the browser's own.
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
            e.preventDefault();
            open(dialog, trigger);
        }
        return;
    }
    const closer = target.closest("[data-k-sheet-close]");
    if (closer) {
        const dialog = closer.closest("dialog");
        if (dialog) {
            e.preventDefault();
            dialog.close();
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

// An address that names a sheet (a reload or a shared link while the no-script :target view was showing) opens it as a modal
// and drops the hash, so the :target view and the modal never show at once.
const named = location.hash.length > 1 ? document.getElementById(decodeURIComponent(location.hash.slice(1))) : null;
if (named && named.matches("dialog[data-k-sheet-dialog]")) {
    history.replaceState(null, "", location.pathname + location.search);
    open(named, document.querySelector(`[data-k-sheet="${CSS.escape(named.id)}"]`));
}
