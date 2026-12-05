// Page morphs. A click on a link inside a [data-vt] row names that row's avatar and name for the view transition, so they become the
// detail page's hero (Features/Shell/VtNames.cs makes the same names there). Only those two elements are named, and only at the
// click, so a page never has two elements with the same name. Navigation itself is untouched (CSS: @view-transition).
const KEY = /^([^-]+)-(.*)$/;

// Mirrors VtNames.Clean: lower case letters, digits and hyphens stay, upper case is lowered, anything else is -x<hex>-.
export function clean(text) {
    let out = '';
    for (const ch of String(text ?? '').trim()) {
        let c = ch.codePointAt(0);
        if (c >= 65 && c <= 90) c += 32;
        out += (c >= 97 && c <= 122) || (c >= 48 && c <= 57) || c === 45 ? String.fromCharCode(c) : '-x' + c.toString(16) + '-';
    }
    return out;
}

// "<kind>-<id>" (the row's data-vt; a kind has no hyphen, an id may be empty) to the hero name, or null when the key is not of that shape.
export function heroName(key) {
    const m = KEY.exec(key ?? '');
    return m ? 'k-hero-' + clean(m[1]) + '-' + clean(m[2]) : null;
}

const named = [];

function clear() {
    while (named.length) named.pop().style.removeProperty('view-transition-name');
}

export function name(el, value) {
    if (!el) return;
    el.style.setProperty('view-transition-name', value);
    named.push(el);
}

function onClick(e) {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    const row = e.target instanceof Element ? e.target.closest('[data-vt]') : null;
    const link = row && (row.matches('a[href]') ? row : row.querySelector('a[href]'));
    if (!row || !link || (link.target && link.target !== '_self')) return;
    const hero = heroName(row.dataset.vt);
    if (!hero) return;
    clear();
    name(row.querySelector('.k-row__avatar, .k-avatar'), hero + '-a');
    name(row.querySelector('.k-row__title'), hero + '-n');
}

// A cross-document transition can still be cut short (the navigation is interrupted, reduced motion switches it off). That is
// expected, not an error: each of its promises rejects, and an unhandled rejection would be reported as a page error. Every
// one gets a handler here.
export function swallow(transition) {
    if (!transition) return;
    for (const key of ['ready', 'finished', 'updateCallbackDone']) {
        try {
            transition[key]?.then?.(undefined, () => {});
        } catch {
            // Reading a promise of a transition that is already gone is not worth reporting either.
        }
    }
}

// Leaving the page. Every page opts in to cross-document transitions, so every departure keeps its transition: the page fades
// into the next, and a clicked row's avatar and name (named at the click) grow into the detail page's hero.
export function onPageSwap(e) {
    swallow(e.viewTransition);
}

if (typeof document !== 'undefined' && 'startViewTransition' in document) {
    document.addEventListener('click', onClick);
    addEventListener('pageswap', onPageSwap);
    addEventListener('pagereveal', (e) => swallow(e.viewTransition));
    // Back to a page kept in memory: nothing stays named from the click that left it.
    addEventListener('pageshow', clear);
}
