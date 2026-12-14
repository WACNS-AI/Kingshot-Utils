// Low-data mode, as the server wrote it on <html> (only while the mode is on): how much slower to poll, and whether to wait while the tab is hidden.
export function multiplier() {
    const root = document.documentElement;
    const n = root && root.getAttribute ? parseInt(root.getAttribute("data-lowdata-poll"), 10) : NaN;
    return isNaN(n) ? 1 : Math.min(Math.max(n, 1), 10);
}

export function pauseHidden() {
    const root = document.documentElement;
    return !!(root && root.hasAttribute && root.hasAttribute("data-lowdata-pause-hidden"));
}
