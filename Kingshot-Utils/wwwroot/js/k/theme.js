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
    form.addEventListener("change", (e) => {
        const input = e.target;
        if (!input || input.name !== "theme") {
            return;
        }
        const before = root.getAttribute("data-theme");
        root.setAttribute("data-theme", input.value);
        save(form, input.value).catch(() => {
            root.setAttribute("data-theme", before);
            const old = form.querySelector('input[name="theme"][value="' + before + '"]');
            if (old) {
                old.checked = true;
            }
            // The choice was not saved: bring the button back so the form can be sent the ordinary way.
            const retry = form.querySelector('button[type="submit"]');
            if (retry) {
                retry.hidden = false;
            }
        });
    });
    // With the choice already saved, the Apply button has nothing left to do.
    const apply = form.querySelector('button[type="submit"]');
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
    item.appendChild(button);
    const signOut = list.lastElementChild;
    list.insertBefore(item, signOut);
}

const form = document.querySelector("form[data-theme-studio]");
if (form) {
    init(form);
    addMenuEntry();
}
