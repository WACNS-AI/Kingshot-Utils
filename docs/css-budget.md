# Stylesheet budget

`Kingshot-Utils/wwwroot/css/site.css` is built from `wwwroot/css/src/*.css` (order in `_order.txt`) by the `BuildSiteCss` MSBuild target. `BudgetTests.RecordedStylesheetBytes` is a ratchet: the file may not grow past it. Lower the number whenever the file shrinks.

## Follow-ups

The stage 3 spec (section 6.3.1) promised a minified build output and a 70 KB budget. Stage 4 only stopped growth (about 194 KB today), so this is a slipped item, not new scope. Measured on the stage 4 final review:

1. **Strip comments in `BuildSiteCss`** (about 35 KB saved, to roughly 158 KB). Cheap, no design work.
2. **Minify the output** (to roughly 140 KB), as a `site.min.css` or in place, with the sources staying readable.
3. **Move page rules onto the shared components** to reach 70 KB. This is design work: the pages layer in `20-*.css` still carries rules that the components in `04-components.css` and `11-kc-components.css` should own (including the older `kc-pager` and `kc-fold` rules in `20-kc-lists.css`).

Gzip is about 42 KB, and neither the app nor `deploy/` turns on response compression; turning it on is a separate cheap win.
