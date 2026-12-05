# Stylesheet budget

`Kingshot-Utils/wwwroot/css/app.css` (public pages) and `admin.css` (admin) are built from `wwwroot/css/v2/app/*.css` and `wwwroot/css/v2/admin/*.css`, joined in file-name order, by the `BuildSiteCss` MSBuild target, whose code is `Kingshot-Utils/Build/SiteCss.cs`. The same step writes `app.min.css` and `admin.min.css`, the same rules without comments or spare whitespace, and those are the files the layouts serve. The readable files stay because the tests read them. Never edit the built files by hand: edit a source, then build.

`BudgetTests.RecordedStylesheetBytes` is a ratchet on `app.min.css`: the file may not grow past it (plus a 2 KB slack). Lower the number whenever the file shrinks.

## Where it stands

| | app.css (readable) | app.min.css (served) |
|---|---|---|
| v2.0 (old site.css retired) | see the file | about 117 KB |

The old `site.css` build (`wwwroot/css/src`, `_order.txt`) is gone.
