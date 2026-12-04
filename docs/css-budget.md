# Stylesheet budget

`Kingshot-Utils/wwwroot/css/site.css` is built from `wwwroot/css/src/*.css` (order in `_order.txt`) by the `BuildSiteCss` MSBuild target, whose code is `Kingshot-Utils/Build/SiteCss.cs`. The same step writes `site.min.css`, the same rules without comments or spare whitespace, and that is the file the layout serves. `site.css` stays readable because the tests read it.

`BudgetTests.RecordedStylesheetBytes` is a ratchet on `site.min.css`: the file may not grow past it. Lower the number whenever the file shrinks.

## Where it stands

| | site.css (readable) | site.min.css (served) | served, Brotli |
|---|---|---|---|
| Stage 4 end | 193,888 bytes | none | about 34 KB |
| Minified build | 193,888 bytes | 132,907 bytes | smaller still |

## Follow-ups

The stage 3 spec (section 6.3.1) set a 70 KB budget. Comment stripping and minifying are done. The rest of the way is fewer page-specific rules: the pages layer in `20-*.css` still carries rules that the components in `04-components.css` and `11-kc-components.css` should own. That work is folded into the v2.0 redesign, which builds components first and holds the 70 KB budget from the start.