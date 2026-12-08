using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;

namespace Kingshot_Utils.Journeys.Journeys;

/// <summary>
/// The Arabic and wrapping rules read in a real browser (design critique fix plan, section 4.4 B): on five pages, at a phone and a
/// desktop width, in English and Arabic, the text that must stay on one line does, countdown tiles share a row, Arabic text has no
/// tracking and no mono face, the footer never ends on a lone word, the page does not scroll sideways and the top-bar carets point
/// down. A fixture with a deliberately wrapping unit label proves the one-line check fails when it should.
/// </summary>
[Collection(JourneyCollection.Name)]
public sealed class ArabicLayoutJourney(JourneySite site, Browser browser)
{
    private static readonly string[] Pages =
    [
        "/",
        "/gift-codes",
        "/events",
        $"/kvk/{SeededSite.KingdomId}",
        $"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}",
    ];

    public static TheoryData<string, int, string> PagesAtEveryLayout
    {
        get
        {
            var data = new TheoryData<string, int, string>();
            foreach (var path in Pages)
            {
                foreach (var (width, language) in new[] { (JourneyPage.PhoneWidth, "en"), (JourneyPage.PhoneWidth, "ar"), (JourneyPage.DesktopWidth, "en"), (JourneyPage.DesktopWidth, "ar") })
                    data.Add(path, width, language);
            }

            return data;
        }
    }

    /// <summary>
    /// Elements whose text must sit on one line. The text is measured, not the element: a block or grid item has one client rectangle
    /// even when its text wraps. A Range over the element's contents gives one rectangle per line fragment; fragments whose top is
    /// within 2px of each other are one line. Takes the selector of the scope to search ("body" for the page).
    /// </summary>
    internal const string OneLineScript = """
        (scope) => {
          // .k-num itself is not here yet: column headers (th.k-num) and two-score cells may wrap by design, and a countdown digit
          // (.k-cd__val) is a roll strip that stacks two digits. Making every number one line is S8-f's rule R2.
          const selector = '.k-pass__value, .k-cd__unit, .k-tab-label, [data-nowrap]';
          const lines = (el) => {
            const range = document.createRange();
            range.selectNodeContents(el);
            const tops = [...range.getClientRects()].filter(r => r.width > 0).map(r => Math.round(r.top)).sort((a, b) => a - b);
            const groups = [];
            for (const t of tops) {
              if (groups.length === 0 || t - groups[groups.length - 1] > 2) groups.push(t);
            }
            return groups.length;
          };
          const bad = [];
          for (const el of document.querySelector(scope).querySelectorAll(selector)) {
            if (el.getClientRects().length === 0 || !(el.textContent || '').trim()) continue;
            const n = lines(el);
            if (n > 1) bad.push(el.tagName.toLowerCase() + '.' + String(el.className).trim().split(/\s+/).join('.') + ' "' + el.textContent.trim().slice(0, 40) + '" is on ' + n + ' lines');
          }
          return bad;
        }
        """;

    /// <summary>The other five checks of the page; each problem is one sentence naming the element.</summary>
    internal const string PageChecksScript = """
        () => {
          const bad = [];
          const name = (el) => el.tagName.toLowerCase() + (el.className ? '.' + String(el.className).trim().split(/\s+/).join('.') : '');
          // 2. every countdown's tiles are on one row
          for (const cd of document.querySelectorAll('.k-cd')) {
            const tiles = [...cd.querySelectorAll('.k-cd__tile')].filter(t => t.getClientRects().length > 0);
            if (tiles.length > 1 && new Set(tiles.map(t => t.offsetTop)).size > 1)
              bad.push('countdown tiles are on more than one row: ' + tiles.map(t => t.offsetTop).join(','));
          }
          // 3. Arabic text has no tracking and no mono face
          const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
          const seen = new Set();
          while (walker.nextNode()) {
            const node = walker.currentNode;
            const el = node.parentElement;
            if (!el || seen.has(el) || !/[؀-ۿ]/.test(node.nodeValue) || el.closest('script, style, noscript') || el.getClientRects().length === 0) continue;
            seen.add(el);
            const cs = getComputedStyle(el);
            const spacing = cs.letterSpacing;
            if (spacing !== 'normal' && spacing !== '0px') bad.push('Arabic text has letter-spacing ' + spacing + ': ' + name(el));
            if (cs.fontFamily.replace(/["']/g, '').startsWith('JetBrains Mono')) bad.push('Arabic text is in the mono face: ' + name(el));
          }
          // 4. the footer's first paragraph does not end on a lone word
          const p = document.querySelector('.k-footer p');
          if (p) {
            const tops = [];
            const words = document.createTreeWalker(p, NodeFilter.SHOW_TEXT);
            while (words.nextNode()) {
              const text = words.currentNode.nodeValue;
              for (const m of text.matchAll(/\S+/g)) {
                const r = document.createRange();
                r.setStart(words.currentNode, m.index);
                r.setEnd(words.currentNode, m.index + m[0].length);
                const rect = r.getClientRects()[0];
                if (rect) tops.push(Math.round(rect.top));
              }
            }
            if (tops.length > 1) {
              const last = tops[tops.length - 1];
              const onLast = tops.filter(t => Math.abs(t - last) <= 2).length;
              if (onLast < 2) bad.push('the footer ends on a lone word');
            }
          }
          // 5. no sideways scroll
          const de = document.documentElement;
          if (de.scrollWidth > de.clientWidth + 1) bad.push('sideways scroll: scrollWidth ' + de.scrollWidth + ' > clientWidth ' + de.clientWidth);
          // 6. carets point down: only the right and bottom borders are drawn
          for (const c of document.querySelectorAll('.k-topnav-caret')) {
            if (c.getClientRects().length === 0) continue;
            const cs = getComputedStyle(c);
            if (cs.borderRightWidth === '0px' || cs.borderBottomWidth === '0px' || cs.borderLeftWidth !== '0px' || cs.borderTopWidth !== '0px')
              bad.push('a top-bar caret is not drawn with its right and bottom borders: ' + name(c));
          }
          return bad;
        }
        """;

    [JourneyTheory]
    [MemberData(nameof(PagesAtEveryLayout))]
    public Task Page_keeps_its_labels_whole_and_its_Arabic_plain(string path, int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(ArabicLayoutJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync(path);

                var problems = new List<string>();
                problems.AddRange(await page.EvaluateAsync<string[]>(OneLineScript, "body"));
                problems.AddRange(await page.EvaluateAsync<string[]>(PageChecksScript));

                Assert.True(problems.Count == 0, $"{path} at {width}px in {language}:\n" + string.Join("\n", problems));
                await journey.AssertCleanAsync();
            }
        );

    [JourneyTheory]
    [MemberData(nameof(JourneyLayouts.All), MemberType = typeof(JourneyLayouts))]
    public Task The_one_line_check_fails_on_a_unit_label_that_wraps(int width, string language) =>
        JourneyPage.RunAsync(
            browser,
            site.BaseUrl,
            width,
            language,
            nameof(ArabicLayoutJourney),
            async journey =>
            {
                var page = journey.Page;
                await journey.GotoAsync("/privacy");

                // The fixture: a unit label squeezed narrower than its word, and made breakable the way the old rule let it break
                // ("MINUTE" / "S"); beside it, the same label left alone, which must pass.
                await page.EvaluateAsync(
                    """
                    () => {
                      const box = document.createElement('div');
                      box.id = 'k-wrap-fixture';
                      box.innerHTML =
                        '<div style="inline-size:2.5rem"><span id="k-wrap-bad" class="k-cd__unit" style="white-space:normal;overflow-wrap:anywhere">MINUTES</span></div>' +
                        '<div style="inline-size:12rem"><span id="k-wrap-good" class="k-cd__unit">MINUTES</span></div>';
                      document.querySelector('main').append(box);
                    }
                    """
                );

                var problems = await page.EvaluateAsync<string[]>(OneLineScript, "#k-wrap-fixture");

                Assert.Single(problems);
                Assert.Contains("lines", problems[0]);
                Assert.Equal(1, await page.EvaluateAsync<int>("document.querySelectorAll('#k-wrap-good').length"));
            }
        );
}
