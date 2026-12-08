using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Pages;
using Microsoft.Playwright;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The Arabic layout check on every page of the site (design critique fix plan 4.4 B, extended by S8-f): every HTML route of
/// <see cref="RouteCatalog"/>, in Arabic, at a phone and a desktop width, as the visitor kind that may open it. One browser context per
/// visitor kind and width, pages opened one after the other, so the whole run is a few minutes. Each page must have <c>dir="rtl"</c>, no
/// sideways scroll, the one-line and Arabic-text checks of <see cref="ArabicLayoutJourney"/>, and three more:
/// R2 (a number reads on one line and is an isolate), R1 and R6 (an alliance tag is a left-to-right isolate, and KvK inside Arabic text is too).
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ArabicEveryRouteJourney(JourneySite site, Browser browser)
{
    /// <summary>R2, R1 and R6 read from the rendered page. Each problem is one sentence naming the element.</summary>
    internal const string RuleChecksScript = """
        () => {
          const bad = [];
          const name = (el) => el.tagName.toLowerCase() + (el.className && el.className.baseVal === undefined ? '.' + String(el.className).trim().split(/\s+/).join('.') : '');
          const lines = (el) => {
            // A countdown value (.k-cd__val) is a row of digit cells (.k-cd__d). While a digit rolls, its cell stacks the old and
            // the new digit in a strip that slides up with a transform, so mid-roll the glyphs sit at two heights although nothing
            // wrapped: "15" rolling to "14" reads as the text "154" on two lines. A cell is measured by its own box (which never
            // moves) instead of its glyphs; any other text by its own line boxes. Cells that do break onto a second row still count.
            const tops = [];
            for (const cell of el.querySelectorAll('.k-cd__d')) {
              const r = cell.getBoundingClientRect();
              if (r.width > 0) tops.push(Math.round(r.top));
            }
            const texts = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
            while (texts.nextNode()) {
              const cell = texts.currentNode.parentElement.closest('.k-cd__d');
              if (cell && el.contains(cell)) continue;
              const range = document.createRange();
              range.selectNodeContents(texts.currentNode);
              for (const r of range.getClientRects()) if (r.width > 0) tops.push(Math.round(r.top));
            }
            tops.sort((a, b) => a - b);
            const groups = [];
            for (const t of tops) if (groups.length === 0 || t - groups[groups.length - 1] > 2) groups.push(t);
            return groups.length;
          };
          // The number as it reads: a rolling countdown cell holds two digits, and only the first (the one leaving) is counted.
          const reads = (el) => {
            const cells = el.querySelectorAll('.k-cd__d');
            return cells.length === 0 ? (el.textContent || '').trim() : [...cells].map(c => (c.querySelector('i') || c).textContent).join('').trim();
          };
          const shown = (el) => el.getClientRects().length > 0 && getComputedStyle(el).visibility !== 'hidden';
          // R2: a number (digits, separators, sign, percent, hash) is one line and an isolate
          const numeric = /^[+\-−#]?\s?[\d.,:%×x/]+(\s?(UTC|%))?$/;
          for (const el of document.querySelectorAll('data.num, .k-num')) {
            const text = reads(el);
            if (el.tagName === 'TH' || !shown(el) || !numeric.test(text)) continue;
            if (lines(el) > 1) bad.push('R2: the number "' + text + '" wraps: ' + name(el));
            if (el.tagName === 'DATA') {
              const cs = getComputedStyle(el);
              if (cs.unicodeBidi !== 'isolate' || cs.direction !== 'ltr') bad.push('R2: data.num "' + text + '" is not a left-to-right isolate');
            }
          }
          const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
          const seen = new Set();
          while (walker.nextNode()) {
            const node = walker.currentNode;
            const el = node.parentElement;
            if (!el || el.closest('script, style, noscript, textarea, option, title') || !shown(el)) continue;
            const text = node.nodeValue;
            // R1: an alliance tag "[ABC]" sits in a bdi dir=ltr
            if (/^\s*\[[A-Za-z0-9]{1,6}\]\s*$/.test(text) && !(el.closest('bdi') && el.closest('bdi').getAttribute('dir') === 'ltr') && !seen.has(el)) {
              seen.add(el);
              bad.push('R1: the tag "' + text.trim() + '" is not in a <bdi dir="ltr">: ' + name(el));
            }
            // R6: KvK inside Arabic text is an isolate (or on a line of its own)
            // A Unicode isolate (LRI ... PDI) around the term counts, as a <bdi dir="ltr"> would: resource texts carry it that way.
            if (/[؀-ۿ]/.test(text) && /\bKvK\b/.test(text.replace(/\u2066[^\u2069]*\u2069/g, "")) && !seen.has(el)) {
              seen.add(el);
              bad.push('R6: "KvK" sits inside Arabic text without its own isolate: ' + name(el) + ' "' + text.trim().slice(0, 50) + '"');
            }
          }
          // R6: an element whose whole text is KvK is an isolate in Arabic pages
          for (const el of document.querySelectorAll('body *')) {
            if (el.children.length === 0 && (el.textContent || '').trim() === 'KvK' && shown(el)) {
              const cs = getComputedStyle(el);
              if (!el.closest('bdi, [dir=ltr]') && cs.unicodeBidi !== 'isolate') bad.push('R6: "KvK" is not isolated: ' + name(el));
            }
          }
          return bad;
        }
        """;

    private static IEnumerable<RouteSample> RoutesFor(PageAccess access) =>
        RouteCatalog.All.Where(s => s.Kind == PageKind.Html && s.Access == access);

    public static TheoryData<PageAccess, int> VisitorsAtEveryWidth
    {
        get
        {
            var data = new TheoryData<PageAccess, int>();
            foreach (var access in new[] { PageAccess.Anyone, PageAccess.User, PageAccess.Owner })
            {
                foreach (var width in new[] { JourneyPage.PhoneWidth, JourneyPage.DesktopWidth })
                    data.Add(access, width);
            }

            return data;
        }
    }

    [JourneyTheory]
    [MemberData(nameof(VisitorsAtEveryWidth))]
    public Task Every_page_reads_right_to_left_without_sideways_scroll_or_broken_text(PageAccess access, int width) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            "ar",
            nameof(ArabicEveryRouteJourney),
            async journey =>
            {
                var page = journey.Page;
                if (access == PageAccess.User)
                    await SignInJourney.SignInAsSeededUserAsync(journey);
                else if (access == PageAccess.Owner)
                    await SignInOwnerAsync(journey);

                var problems = new List<string>();
                var opened = 0;
                foreach (var sample in RoutesFor(access))
                {
                    var path = RouteCatalog.UrlFor(sample, site.Seeded);
                    // The owner's sign-in and claim pages redirect once the owner is in; a guest sees them.
                    await journey.GotoAsync(path);
                    opened++;
                    var found = new List<string>();
                    found.AddRange(await page.EvaluateAsync<string[]>(ArabicLayoutJourney.OneLineScript, "body"));
                    found.AddRange(await page.EvaluateAsync<string[]>(ArabicLayoutJourney.PageChecksScript));
                    found.AddRange(await page.EvaluateAsync<string[]>(RuleChecksScript));
                    problems.AddRange(found.Select(f => $"{sample.Template} ({path}): {f}"));
                }

                Assert.True(opened > 0, $"No pages for {access}");
                Assert.True(problems.Count == 0, $"{access} at {width}px in Arabic, {opened} pages:\n" + string.Join("\n", problems));
                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task R2_reads_a_rolling_countdown_digit_as_one_line_and_still_fails_a_number_that_wraps(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(ArabicEveryRouteJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/privacy");

                // The fixture, in the markup js/k/countdown.js builds: a seconds value "15" caught mid-roll to "14" (the strip of the
                // last cell holds 5 and 4 and has slid part of the way up), a three-digit day count at rest, a value whose cells were
                // forced onto two rows, and a plain number squeezed until it breaks. The first two must pass, the last two must fail.
                await page.EvaluateAsync(
                    """
                    () => {
                      const cells = (digits, rolling) => [...digits].map((d, i) => rolling && i === digits.length - 1
                        ? '<span class="k-cd__d"><span class="k-cd__s" style="transform:translateY(-20%)"><i>' + d + '</i><i>4</i></span></span>'
                        : '<span class="k-cd__d"><span class="k-cd__s"><i>' + d + '</i></span></span>').join('');
                      const tile = (id, inner, style) => '<span class="k-cd__tile"><b id="' + id + '" class="k-cd__val k-num"' + (style ? ' style="' + style + '"' : '') + '>' + inner + '</b></span>';
                      const box = document.createElement('div');
                      box.id = 'k-r2-fixture';
                      box.innerHTML =
                        '<time class="k-cd" dir="ltr"><span class="k-cd__tiles">' +
                        tile('k-r2-rolling', cells('15', true)) +
                        tile('k-r2-days', cells('154', false)) +
                        tile('k-r2-split', cells('1540', false), 'flex-wrap:wrap;inline-size:1.5em') +
                        '</span></time>' +
                        '<div style="inline-size:2rem"><b id="k-r2-plain" class="k-num" style="white-space:normal;overflow-wrap:anywhere">12,345,678</b></div>';
                      document.querySelector('main').append(box);
                    }
                    """
                );

                var problems = (await page.EvaluateAsync<string[]>(RuleChecksScript)).Where(p => p.StartsWith("R2:", StringComparison.Ordinal)).ToList();

                Assert.Equal(2, problems.Count);
                Assert.Contains(problems, p => p.Contains("\"1540\" wraps", StringComparison.Ordinal));
                Assert.Contains(problems, p => p.Contains("\"12,345,678\" wraps", StringComparison.Ordinal));
            }
        );

    internal static async Task SignInOwnerAsync(JourneyPage journey)
    {
        await journey.GotoAsync("/admin/login");
        await journey.PasswordField.FillAsync(AdminSession.OwnerPassword);
        await journey.Page.GetByRole(AriaRole.Button, new() { Name = "تسجيل الدخول", Exact = true }).ClickAsync();
        await Assertions.Expect(journey.Page).ToHaveURLAsync(new Regex("/admin$"));
    }
}
