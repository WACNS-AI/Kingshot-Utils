// "Copy for chat": a format button in the sheet fetches the text for its kind and key, copies it and says so in the sheet's
// status line. The open-app links and the native share button appear only when they apply. The last choice is remembered in
// localStorage, and for a signed-in reader saved on the account (POST /share/chat/format). The text itself comes from the server.
// The key the privacy catalog lists for this choice (S6 spec 5.7). Storage may be blocked: the choice is then simply not kept.
const STORAGE_KEY = "ku.chat.format";
const TIMEOUT_MS = 3000;

function readChoice() {
    try {
        return window.localStorage.getItem(STORAGE_KEY);
    } catch {
        return null;
    }
}

function writeChoice(format) {
    try {
        window.localStorage.setItem(STORAGE_KEY, format);
    } catch {
        // Blocked storage: the account copy (signed in) still keeps it.
    }
}

function markAll(format) {
    document.querySelectorAll("[data-chat-choices]").forEach((box) => markRemembered(box, format ?? ""));
}

function choicesOf(element) {
    return element.closest("[data-chat-choices]");
}

async function fetchText(box, format) {
    const url =
        `/share/chat/${encodeURIComponent(box.dataset.chatKind)}/${encodeURIComponent(box.dataset.chatKey)}` +
        `?format=${encodeURIComponent(format)}`;
    const response = await fetch(url, {
        headers: { Accept: "application/json" },
        credentials: "same-origin",
        signal: AbortSignal.timeout(TIMEOUT_MS),
    });
    if (!response.ok) {
        throw new Error(`status ${response.status}`);
    }
    return response.json();
}

// The selection copy needs its textarea inside the open dialog: a modal's focus trap and top layer hide anything appended outside it.
async function copyText(text, host) {
    if (navigator.clipboard && window.isSecureContext) {
        try {
            await navigator.clipboard.writeText(text);
            return true;
        } catch {
            // Fall through to the selection copy below.
        }
    }
    const area = document.createElement("textarea");
    area.value = text;
    area.setAttribute("readonly", "");
    area.style.position = "fixed";
    area.style.opacity = "0";
    host.append(area);
    area.select();
    const copied = document.execCommand("copy");
    area.remove();
    return copied;
}

function showOpenLinks(box, text) {
    const encoded = encodeURIComponent(text);
    const fits = encoded.length <= Number(box.dataset.chatMaxUrl);
    const whatsapp = box.querySelector('[data-chat-open="whatsapp"]');
    const line = box.querySelector('[data-chat-open="line"]');
    whatsapp.hidden = !fits;
    line.hidden = !fits;
    if (fits) {
        whatsapp.href = `https://wa.me/?text=${encoded}`;
        line.href = `https://line.me/R/msg/text/?${encoded}`;
    }
}

function markRemembered(box, format) {
    box.querySelectorAll("[data-chat-format]").forEach((button) => {
        if (button.dataset.chatFormat === format) {
            button.setAttribute("aria-current", "true");
        } else {
            button.removeAttribute("aria-current");
        }
    });
}

async function rememberOnAccount(box, format) {
    if (box.dataset.chatSignedIn !== "1") {
        return;
    }
    const body = new URLSearchParams({ format });
    const token = box.querySelector('input[name="__RequestVerificationToken"]');
    if (token) {
        body.set("__RequestVerificationToken", token.value);
    }
    try {
        await fetch("/share/chat/format", { method: "POST", body, credentials: "same-origin" });
    } catch {
        // The local choice is kept; the account copy is best effort.
    }
}

async function choose(button) {
    const box = choicesOf(button);
    const format = button.dataset.chatFormat;
    const status = box.querySelector(".k-chat-share__status");
    box.setAttribute("aria-busy", "true");
    status.textContent = box.dataset.msgLoading;
    try {
        // ClipboardItem takes the text as a promise, so the write starts inside this click and Safari keeps the user gesture
        // while the text is fetched. Without ClipboardItem the text is fetched first and copied with the fallback.
        const pending = fetchText(box, format).then(({ text }) => {
            box.chatText = text;
            return text;
        });
        let copied = false;
        if (window.ClipboardItem && navigator.clipboard && navigator.clipboard.write) {
            try {
                const item = new ClipboardItem({ "text/plain": pending.then((text) => new Blob([text], { type: "text/plain" })) });
                await navigator.clipboard.write([item]);
                copied = true;
            } catch {
                copied = false;
            }
        }
        const text = await pending;
        if (!copied) {
            copied = await copyText(text, box.closest("dialog") ?? document.body);
        }
        if (!copied) {
            throw new Error("copy refused");
        }
        status.textContent = box.dataset.msgCopied.replace("{0}", button.textContent.trim());
        showOpenLinks(box, text);
        const native = box.querySelector("[data-chat-native]");
        native.hidden = typeof navigator.share !== "function";
        writeChoice(format);
        markAll(format);
        rememberOnAccount(box, format);
    } catch {
        status.textContent = box.dataset.msgError;
    } finally {
        box.removeAttribute("aria-busy");
    }
}

async function shareNatively(button) {
    const box = choicesOf(button);
    if (!box.chatText || typeof navigator.share !== "function") {
        return;
    }
    try {
        await navigator.share({ text: box.chatText });
    } catch (error) {
        // Closing the share sheet rejects with AbortError; that is not a failure.
        if (!error || error.name !== "AbortError") {
            box.querySelector(".k-chat-share__status").textContent = box.dataset.msgError;
        }
    }
}

// A signed-in reader's saved format fills in the local choice when this device has none yet.
async function syncSavedFormat() {
    if (readChoice() || !document.querySelector('[data-chat-signed-in="1"]')) {
        return;
    }
    try {
        const response = await fetch("/share/chat/format", { headers: { Accept: "application/json" }, credentials: "same-origin" });
        if (response.status === 200) {
            const { format } = await response.json();
            if (format) {
                writeChoice(format);
                markAll(format);
            }
        }
    } catch {
        // Nothing saved, or offline: the sheet simply has no remembered choice.
    }
}

document.addEventListener("click", (event) => {
    const format = event.target.closest("[data-chat-format]");
    if (format && choicesOf(format)) {
        event.preventDefault();
        choose(format);
        return;
    }
    const native = event.target.closest("[data-chat-native]");
    if (native && choicesOf(native)) {
        event.preventDefault();
        shareNatively(native);
    }
});

markAll(readChoice());
syncSavedFormat();
