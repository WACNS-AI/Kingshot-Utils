// A feature that listens on the whole document or runs a timer must start once per page, even if its file were loaded twice.
// swap.js loads each module once by path, so this is a second line of defence, not the first.
export function first(name) {
    const seen = window.ksStarted || (window.ksStarted = {});
    if (seen[name]) {
        return false;
    }
    seen[name] = true;
    return true;
}
