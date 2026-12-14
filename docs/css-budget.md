# Stylesheet and script budget

`app.css` and `admin.css` are built from `wwwroot/css/v2/app` and `wwwroot/css/v2/admin` (files joined in file-name order) by the `BuildSiteCss` MSBuild target, whose code is `Kingshot-Utils/Build/SiteCss.cs`. The same step writes `app.min.css` and `admin.min.css`, the same rules without comments or spare whitespace; those are the files the layouts serve. The readable files stay because the tests read them. Never hand-edit any of the four: edit a source, build, commit the output.

The page-level byte budget (gzip, per route) is in [performance-budget.md](performance-budget.md). `BudgetTests` holds the numbers. All of them are test constants; nothing a visitor or owner can set depends on them.

## Where it stands

| | Before 4.2 | Now | Ceiling in `BudgetTests` | Brotli (now) |
|---|---|---|---|---|
| app.min.css (every page) | 117,421 | 114,683 | recorded 114,700 (+2 KB slack) | about 16 KB |
| admin.min.css (owner pages, on top of app) | 27,031 | 29,769 | 40,000 | about 4 KB |
| Script, a page with no feature module (core + layout hooks) | 36 KB ceiling | 32,734 | 33 KB | |
| Script, core alone | 15 KB ceiling | 14,611 | 15 KB | |
| Script, heaviest feature page (home) | 52 KB ceiling | 49,305 | 50 KB | |

## The 70 KB stylesheet target is not met

The v2 plan asks for `app.min.css` at 70,000 bytes or less. It stands at 114,683. Task 4.2 took what could be taken without changing a page and recorded the rest here, so the number is a decision and not a surprise.

What was done: the style guide's rules (`90-style-guide.css`, 2.7 KB of source) are used by one owner page, `/admin/style`, so they moved to the owner bundle (`admin/70-style-guide.css`); every visitor stopped downloading them. A scan of every class in `app.css` against the views, C# and scripts found nothing else that only the owner layout uses, and `AppCssClassUsageTests` already keeps rules for unused classes out.

What was measured and why it does not close the gap (all figures bytes of `app.min.css` before the move):

- **Syntax tricks are small.** Dropping leading zeros (`0.5` to `.5`), three-digit hex and merging the adjacent `@layer` blocks saves about 1 KB together.
- **Identical declarations are common but cannot be merged for free.** 99 groups of rules share a whole body and about 9 KB would go if each group became one selector list. A merge moves a declaration earlier in the file, which is only safe when no rule in between sets the same property on an element the moved selector can match. A strict automatic check allowed 0.4 KB; relaxing it by selector (page rules for different pages do not meet on one element) allowed about 1.9 KB in groups of up to 14 selectors. The unchecked upper bound, ignoring the cascade, is 13.7 KB. None of it was applied: the gain is under 2 percent and a shared "pattern" file of selectors from unrelated pages is harder to read than the repeated lines.
- **Custom property names are 15 KB.** `--k-space-3` and friends appear 22 KB worth of times. Renaming them in the served file would save about 15 KB raw and about nothing over Brotli, would make the served file harder to read in DevTools, and the theme studio and several views read and set those names. Not done.
- **The size is the pages.** Page files (`60-*.css`) are about 47 KB of the 115 KB, the shell, components and themes the rest. Home alone is 10.7 KB, KvK 6.4 KB, events 6 KB. A page's rules are already built on the shared components (`k-card`, `k-stat`, `k-row`, `k-cd`); what is left is layout and tone that belongs to the page. Reaching 70 KB with every page looking exactly as it does means either moving whole pages' rules into variants of components (changing view markup on most pages, and the tests that read `app.css`) or serving page rules only on the pages that use them.

Options for the owner, cheapest first:

1. Keep the ratchet (this task). Visitors download about 16 KB over Brotli; the raw number only matters to the parser.
2. Serve the page files as their own stylesheets, linked by the views that need them (core would be about 67 KB). It is the one change that meets 70 KB without touching a look, at the cost of a second request on page views and a build change. It changes where tests read page rules from.
3. A deliberate component pass across the page files, one page per PR, with the screenshot suite (`SCREENSHOTS_DIR`, `screens.txt`) as the before/after check.

## Script budget

Two ceilings were tightened to the measured size plus about 1 KB, because slack is room for a feature to arrive unreviewed:

- A page with no feature module carries core and the five layout hooks (aurora, theme studio, transitions, sheet, spotlight): 32,734 bytes, ceiling 33 KB (was 36 KB, raised during integration).
- A feature page (home is the heaviest) adds its modules: 49,305 bytes, ceiling 50 KB (was 52 KB).
- Core alone stays at 15 KB; it is 14,611 bytes.

Shrinking the script itself was left alone: every hook is a visible feature of the shell, and cutting one to lower a test constant is the wrong trade.
