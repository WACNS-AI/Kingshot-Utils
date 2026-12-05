// Theme studio (K/_LayoutHookStudio, K/_ThemeStudio). The form works without this file: it posts to /theme and the server answers
// with a redirect. With it, choosing a theme sets data-theme on <html> at once and saves the choice with fetch, so the sheet stays
// open and nothing reloads. If the save fails, the page goes back to the theme it had and the form is left to submit normally.
const root = document.documentElement;

function save(form, theme) {
    const body = new URLSearchParams(new FormData(form));
    body.set("theme", theme);
    // The antiforgery token is a hidden field of the form, so it travels in the body like a normal post. "manual" keeps the
    // browser from following the 303 back to the page: only the cookie and the saved choice matter here.
    return fetch(form.action, {
        method: "POST",
        body,
        credentials: "same-origin",
        redirect: "manual",
        headers: { "Content-Type": "application/x-www-form-urlencoded" },
    }).then((response) => {
        if (!(response.ok || response.type === "opaqueredirect")) {
            throw new Error("theme");
        }
    });
}

function init(form) {
    const status = form.querySelector(".k-studio-status");
    const apply = form.querySelector('button[type="submit"]');
    // The theme the server last confirmed. A failed save goes back to this one, not to whatever the page showed when the pick
    // was made (a second pick may have been made since).
    let confirmed = root.getAttribute("data-theme");
    let latest = 0;
    // Saves go out one after another, so a quick second pick can never be overwritten by an earlier save that lands last.
    let queue = Promise.resolve();

    form.addEventListener("change", (e) => {
        const input = e.target;
        if (!input || input.name !== "theme") {
            return;
        }
        const pick = ++latest;
        root.setAttribute("data-theme", input.value);
        if (status) {
            status.textContent = "";
        }
        const value = input.value;
        const saved = queue.then(() => save(form, value));
        queue = saved.catch(() => {});
        saved.then(
            () => {
                confirmed = value;
            },
            () => {
                if (pick !== latest) {
                    // A newer pick is on its way and decides what the page shows.
                    return;
                }
                root.setAttribute("data-theme", confirmed);
                const old = form.querySelector('input[name="theme"][value="' + confirmed + '"]');
                if (old) {
                    old.checked = true;
                }
                if (status) {
                    status.textContent = status.getAttribute("data-failed") || "";
                }
                // Not saved: bring the button back so the form can be sent the ordinary way.
                if (apply) {
                    apply.hidden = false;
                }
            }
        );
    });
    // With the choice saved as it is picked, the Apply button has nothing left to do.
    if (apply) {
        apply.hidden = true;
    }
}

// The account menu gets the same entry as the footer. Both open the one sheet.
function addMenuEntry() {
    const footerButton = document.querySelector(".k-studio-open");
    const list = document.querySelector("#acct-pop .k-pop-list");
    if (!footerButton || !list) {
        return;
    }
    const item = document.createElement("li");
    const button = document.createElement("button");
    button.type = "button";
    button.className = "k-pop-link";
    button.textContent = footerButton.textContent;
    button.setAttribute("data-k-sheet", "studio-sheet");
    button.setAttribute("commandfor", "studio-sheet");
    button.setAttribute("command", "show-modal");
    button.setAttribute("aria-haspopup", "dialog");
    // The popover would stay open behind the sheet: close it as the entry opens the sheet (sheet.js and the invoker command open it).
    button.addEventListener("click", () => {
        const pop = document.getElementById("acct-pop");
        if (pop && pop.hidePopover) {
            try {
                pop.hidePopover();
            } catch (err) {
                // Already closed.
            }
        }
    });
    item.appendChild(button);
    const signOut = list.lastElementChild;
    list.insertBefore(item, signOut);
}

const form = document.querySelector("form[data-theme-studio]");
if (form) {
    init(form);
    addMenuEntry();
}
