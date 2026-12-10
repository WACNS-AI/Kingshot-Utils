// /account/privacy: what this browser keeps for the site (the device hint and a signed-out visitor's recent searches). Those values never reach
// the server, so the page cannot count them: this script says whether each one is set and clears it on a click. Nothing is sent anywhere.
// Without the script the rows stay hidden and the note under the table explains where the values live.
import { first } from "../shared/once.js";

const keys = { "device-hint": "ku.me.governor", "recents": "kc.recents.v1" };

function isSet(name) {
    try {
        return window.localStorage.getItem(name) !== null;
    } catch {
        return false;
    }
}

function drop(name) {
    try {
        window.localStorage.removeItem(name);
        return true;
    } catch {
        return false;
    }
}

if (first("my-data")) {
    const block = document.querySelector("[data-my-browser-block]");
    for (const row of document.querySelectorAll("[data-my-browser]")) {
        const name = keys[row.getAttribute("data-my-browser")];
        if (!name) {
            continue;
        }
        const state = row.querySelector("[data-my-browser-state]");
        const action = row.querySelector("[data-my-browser-action]");
        const button = row.querySelector("[data-my-browser-clear]");
        const show = (set, text) => {
            if (state) {
                state.textContent = text ?? (set ? state.getAttribute("data-set-text") : state.getAttribute("data-empty-text")) ?? "";
            }
            if (action) {
                action.hidden = !set;
            }
        };
        show(isSet(name));
        if (button) {
            button.addEventListener("click", (event) => {
                event.preventDefault();
                show(false, drop(name) ? state?.getAttribute("data-done-text") : state?.getAttribute("data-error-text"));
            });
        }
    }
    if (block) {
        block.hidden = false;
    }
}
