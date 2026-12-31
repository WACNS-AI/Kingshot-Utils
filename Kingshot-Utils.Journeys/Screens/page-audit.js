// What PageAuditTests measures in the browser. Called with the name of one part; returns JSON text.
async (part) => {
  const shown = (el) => {
    const cs = getComputedStyle(el);
    if (cs.visibility === 'hidden' || cs.display === 'none' || Number(cs.opacity) === 0) return false;
    return [...el.getClientRects()].some(r => r.width > 1 && r.height > 1);
  };
  const name = (el) => {
    const cls = typeof el.className === 'string' ? el.className.trim().split(/\s+/).filter(Boolean).slice(0, 4).join('.') : '';
    return el.tagName.toLowerCase() + (el.id ? '#' + el.id : '') + (cls ? '.' + cls : '');
  };
  const words = (el) => (el.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 70);
  const ownText = (el) => [...el.childNodes].some(n => n.nodeType === 3 && n.nodeValue.trim());
  const first = (list, n) => ({ count: list.length, items: list.slice(0, n) });
  // Screen-reader-only text is clipped to a pixel on purpose.
  const hiddenForSight = (el) => !!el.closest('.k-sr, .sr-only, .visually-hidden, .k-vh') || (el.offsetWidth <= 1 && el.offsetHeight <= 1);

  const overflow = () => {
    const root = document.documentElement;
    const width = root.clientWidth;
    const wide = [];
    if (root.scrollWidth > width + 1) {
      for (const el of document.body.querySelectorAll('*')) {
        const r = el.getBoundingClientRect();
        if (r.width > 0 && (r.right > width + 1 || r.left < -1) && shown(el) && !hiddenForSight(el)) {
          let scroller = el.parentElement;
          while (scroller && getComputedStyle(scroller).overflowX === 'visible') scroller = scroller.parentElement;
          if (!scroller || scroller === document.body || scroller === root) wide.push(name(el) + ' ' + Math.round(r.left) + '..' + Math.round(r.right));
        }
      }
    }
    return { scrollWidth: root.scrollWidth, clientWidth: width, wide: wide.slice(0, 8) };
  };

  const clipped = () => {
    const out = [];
    for (const el of document.body.querySelectorAll('*')) {
      if (!ownText(el) || !shown(el) || hiddenForSight(el) || el.closest('svg, select, textarea')) continue;
      const cs = getComputedStyle(el);
      const over = el.scrollWidth - el.clientWidth;
      const tall = el.scrollHeight - el.clientHeight;
      if (cs.display !== 'inline' && over > 1) {
        out.push({ el: name(el), text: words(el), how: cs.overflowX === 'visible' ? 'spills out of its box' : cs.textOverflow === 'ellipsis' ? 'ellipsis' : 'cut or scrolls', px: over });
      } else if (cs.display !== 'inline' && tall > 4 && cs.overflowY !== 'visible' && cs.overflowY !== 'auto' && cs.overflowY !== 'scroll') {
        out.push({ el: name(el), text: words(el), how: 'cut at the bottom', px: tall });
      }
    }
    return out;
  };

  if (part === 'overflow') return JSON.stringify(overflow());

  if (part === 'doubleText') {
    const root = document.documentElement;
    const before = root.style.fontSize;
    root.style.fontSize = '200%';
    await new Promise(r => setTimeout(r, 60));
    const result = { overflow: overflow(), clipped: first(clipped().filter(c => c.how !== 'ellipsis'), 8) };
    root.style.fontSize = before;
    await new Promise(r => setTimeout(r, 60));
    return JSON.stringify(result);
  }

  const summary = (violations) => violations.map(v => ({
    rule: v.id, impact: v.impact, help: v.help, count: v.nodes.length,
    nodes: v.nodes.slice(0, 6).map(n => ({
      target: n.target.join(' '),
      html: n.html.slice(0, 160),
      why: [...n.any, ...n.all, ...n.none].map(c => c.message).join(' | ').slice(0, 260),
    })),
  }));

  if (part === 'axe') {
    const result = await window.axe.run(document, { resultTypes: ['violations'], runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'] });
    return JSON.stringify(summary(result.violations));
  }

  if (part.startsWith('contrast:')) {
    const root = document.documentElement;
    const before = root.getAttribute('data-theme');
    root.setAttribute('data-theme', part.slice('contrast:'.length));
    await new Promise(r => setTimeout(r, 350));
    const result = await window.axe.run(document, { resultTypes: ['violations'], runOnly: { type: 'rule', values: ['color-contrast'] } });
    if (before === null) root.removeAttribute('data-theme'); else root.setAttribute('data-theme', before);
    await new Promise(r => setTimeout(r, 350));
    return JSON.stringify(summary(result.violations));
  }

  // part === 'measure'
  const arabicPage = document.documentElement.lang.startsWith('ar');
  const targets = [];
  for (const el of document.querySelectorAll('a[href], button, input:not([type=hidden]), select, textarea, summary, [role=button], [role=switch], [role=tab]')) {
    if (!shown(el) || hiddenForSight(el)) continue;
    // A check box or radio is as big as the label that wraps or names it.
    const label = el.matches('input[type=checkbox], input[type=radio]') ? el.closest('label') || (el.id && document.querySelector('label[for="' + CSS.escape(el.id) + '"]')) : null;
    const r = (label || el).getBoundingClientRect();
    // A link inside a sentence is exempt (WCAG 2.5.8).
    if (el.tagName === 'A' && getComputedStyle(el).display === 'inline' && el.parentElement && words(el.parentElement).length > words(el).length + 12) continue;
    if (r.height < 43.5 || r.width < 43.5) targets.push({ el: name(el), text: words(el) || el.getAttribute('aria-label') || '', w: Math.round(r.width), h: Math.round(r.height) });
  }

  const foreign = [];
  const keys = [];
  const small = {};
  const sizes = {};
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  while (walker.nextNode()) {
    const text = walker.currentNode.nodeValue.replace(/\s+/g, ' ').trim();
    const el = walker.currentNode.parentElement;
    if (!text || !el || el.closest('script, style, noscript, template') || !shown(el)) continue;
    if (/^[A-Z][A-Za-z0-9]+(\.[A-Z][A-Za-z0-9_]+)+$/.test(text)) keys.push(name(el) + ': ' + text);
    if (hiddenForSight(el)) continue;
    const size = Math.round(parseFloat(getComputedStyle(el).fontSize) * 10) / 10;
    sizes[size] = (sizes[size] || 0) + 1;
    if (size < 12) small[name(el)] = size + 'px "' + text.slice(0, 30) + '"';
    const isolated = el.closest('bdi, [dir=ltr], [dir=auto], [translate=no], code, pre, kbd, [lang]:not(html)');
    if (arabicPage && !isolated && !/[؀-ۿ]/.test(text) && /[A-Za-z]{3,}/.test(text)) foreign.push(name(el) + ': ' + text.slice(0, 80));
    if (!arabicPage && !isolated && /[؀-ۿ]/.test(text)) foreign.push(name(el) + ': ' + text.slice(0, 80));
  }

  const long = [];
  for (const p of document.querySelectorAll('main p, main li, main dd')) {
    if (!ownText(p) || !shown(p) || words(p).length < 60) continue;
    const range = document.createRange();
    range.selectNodeContents(p);
    const lines = new Set([...range.getClientRects()].map(r => Math.round(r.top))).size;
    const perLine = (p.textContent || '').trim().length / Math.max(1, lines);
    if (lines > 1 && perLine > 85) long.push(name(p) + ' ~' + Math.round(perLine) + ' characters a line');
  }

  const main = document.querySelector('main') || document.body;
  return JSON.stringify({
    title: document.title,
    theme: document.documentElement.getAttribute('data-theme'),
    dir: document.documentElement.dir,
    screens: Math.round((document.documentElement.scrollHeight / innerHeight) * 10) / 10,
    headings: [...main.querySelectorAll('h1, h2, h3, h4')].filter(shown).slice(0, 40).map(h => h.tagName + ' ' + words(h)),
    filledButtons: [...main.querySelectorAll('.k-btn--filled')].filter(shown).map(words).slice(0, 20),
    overflow: overflow(),
    clipped: first(clipped(), 25),
    smallTargets: first(targets, 25),
    otherLanguage: first([...new Set(foreign)], 25),
    resourceKeys: first([...new Set(keys)], 10),
    smallText: first(Object.entries(small).map(([k, v]) => k + ' ' + v), 15),
    fontSizes: sizes,
    longLines: first(long, 8),
    brokenImages: [...document.images].filter(i => i.complete && i.naturalWidth === 0 && shown(i)).map(i => i.getAttribute('src')).slice(0, 10),
    repeatedIds: [...new Set([...document.querySelectorAll('[id]')].map(e => e.id).filter((id, i, all) => all.indexOf(id) !== i))].slice(0, 10),
  });
}
