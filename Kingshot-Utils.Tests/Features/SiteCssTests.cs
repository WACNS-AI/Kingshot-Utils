using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The dark-and-gold theme lives in site.css custom properties. These checks keep the tokens defined, the text pairs
/// readable (WCAG AA), and the raw colours confined to the <c>:root</c> token block.
/// </summary>
public class SiteCssTests
{
    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    internal static string SiteCss => File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "site.css"));

    private static string CssPath => Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "site.css");

    private static string Layout => File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "Views", "Shared", "_Layout.cshtml"));

    private static readonly Regex RootBlock = new(@":root\s*\{([^}]*)\}", RegexOptions.Compiled);
    private static readonly Regex Declaration = new(@"(--ks-[\w-]+)\s*:\s*([^;]+);", RegexOptions.Compiled);

    /// <summary>The first <c>:root { … }</c> block: the token definitions.</summary>
    internal static Dictionary<string, string> RootTokens(string css)
    {
        var block = RootBlock.Match(css);
        Assert.True(block.Success, "site.css has no :root token block");
        return Declaration.Matches(block.Groups[1].Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());
    }

    /// <summary>Resolves a token to its six-digit hex, following <c>var(--ks-…)</c> references.</summary>
    internal static string Hex(Dictionary<string, string> tokens, string name)
    {
        for (var depth = 0; depth < 10; depth++)
        {
            Assert.True(tokens.TryGetValue(name, out var value), $"token {name} is not defined in :root");
            var hex = Regex.Match(value!, @"^#([0-9A-Fa-f]{6})$");
            if (hex.Success)
                return "#" + hex.Groups[1].Value.ToUpperInvariant();
            var reference = Regex.Match(value!, @"^var\((--ks-[\w-]+)\)$");
            Assert.True(reference.Success, $"{name} must be a hex colour or a token reference, was '{value}'");
            name = reference.Groups[1].Value;
        }
        throw new InvalidOperationException($"token reference chain too deep for {name}");
    }

    private static double Luminance(string hex)
    {
        double Channel(int offset)
        {
            var c = Convert.ToInt32(hex.Substring(offset, 2), 16) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    internal static double Contrast(string a, string b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [Fact]
    public void Every_custom_property_used_is_defined()
    {
        var css = SiteCss;
        var used = Regex.Matches(css, @"var\((--ks-[\w-]+)").Select(m => m.Groups[1].Value).ToHashSet();
        var defined = Declaration.Matches(css).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.NotEmpty(used);
        var missing = used.Where(name => !defined.Contains(name)).ToList();
        Assert.True(missing.Count == 0, "undefined: " + string.Join(", ", missing));
    }

    [Fact]
    public void No_raw_colours_outside_tokens()
    {
        var css = SiteCss;
        var rootEnd = RootBlock.Match(css).Index + RootBlock.Match(css).Length;
        var afterRoot = css[rootEnd..];

        var offenders = afterRoot
            .Split('\n')
            .Where(line => !line.Contains("/* raw-ok */"))
            .Select(line => Regex.Replace(line, @"var\([^)]*\)", "")) // a var() fallback may carry a literal
            .Where(line => Regex.IsMatch(line, @"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\bhsla?\("))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("--ks-text", "--ks-bg")]
    [InlineData("--ks-text", "--ks-panel")]
    [InlineData("--ks-text-mute", "--ks-panel")]
    [InlineData("--ks-text-faint", "--ks-bg")]
    [InlineData("--ks-gold", "--ks-panel")]
    [InlineData("--ks-gold-bright", "--ks-panel")]
    [InlineData("--ks-enemy-text", "--ks-panel")]
    [InlineData("--ks-win", "--ks-panel")]
    [InlineData("--ks-info", "--ks-panel")]
    [InlineData("--ks-on-gold", "--ks-gold-deep")]
    [InlineData("--ks-ember", "--ks-panel")]
    [InlineData("--ks-on-gold", "--ks-enemy")]
    [InlineData("--ks-on-gold", "--ks-ember")]
    [InlineData("--ks-on-gold", "--ks-wool-woad")]
    [InlineData("--ks-on-gold", "--ks-action")]
    [InlineData("--ks-wool-rose", "--ks-panel")]
    public void Text_pairs_meet_AA(string foreground, string background)
    {
        var tokens = RootTokens(SiteCss);
        var ratio = Contrast(Hex(tokens, foreground), Hex(tokens, background));
        Assert.True(ratio >= 4.5, $"{foreground} on {background} is {ratio:F2}:1, below 4.5:1");
    }

    /// <summary>
    /// The batch 8 status chip is <c>color-mix(in srgb, tone 14%, panel)</c>, so the tone text sits on that tint.
    /// Mixing in sRGB is a straight per-channel blend of the gamma-encoded values.
    /// </summary>
    private static string MixSrgb(string tone, string panel, double toneShare)
    {
        var parts = new[] { 1, 3, 5 }.Select(offset =>
        {
            var t = Convert.ToInt32(tone.Substring(offset, 2), 16);
            var p = Convert.ToInt32(panel.Substring(offset, 2), 16);
            return ((int)Math.Round(toneShare * t + (1 - toneShare) * p)).ToString("X2");
        });
        return "#" + string.Concat(parts);
    }

    [Theory]
    [InlineData("--ks-win")]
    [InlineData("--ks-ember")]
    [InlineData("--ks-enemy-text")]
    [InlineData("--ks-info")]
    public void Status_chip_tones_meet_AA_on_panel_and_on_their_tint(string tone)
    {
        var tokens = RootTokens(SiteCss);
        var toneHex = Hex(tokens, tone);
        var panel = Hex(tokens, "--ks-panel");
        var tint = MixSrgb(toneHex, panel, 0.14);

        var onPanel = Contrast(toneHex, panel);
        var onTint = Contrast(toneHex, tint);
        Assert.True(onPanel >= 4.5, $"{tone} on --ks-panel is {onPanel:F2}:1, below 4.5:1");
        Assert.True(onTint >= 4.5, $"{tone} on its 14% tint {tint} is {onTint:F2}:1, below 4.5:1");
    }

    [Fact]
    public void Arabic_display_font_is_reem_kufi()
    {
        var blocks = Regex.Matches(SiteCss, @":lang\(ar\)\s*\{([^}]*)\}").Select(m => m.Groups[1].Value);
        Assert.Contains(
            blocks,
            body =>
                Declaration
                    .Matches(body)
                    .Any(d => d.Groups[1].Value == "--ks-font-display" && d.Groups[2].Value.Trim() == "\"Reem Kufi\", sans-serif")
        );
    }

    [Fact]
    public void Dark_ink_on_gold_deep_is_the_brief_value()
    {
        var tokens = RootTokens(SiteCss);
        Assert.Equal("#1A1610", Hex(tokens, "--ks-on-gold"));
    }

    private static string FontsDir => Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "fonts");

    private static readonly Regex FontFaceSrc = new(@"src:\s*url\(""?([^"")]+)""?\)", RegexOptions.Compiled);

    [Fact]
    public void Every_font_face_points_to_an_existing_woff2()
    {
        var urls = FontFaceSrc.Matches(SiteCss).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(4, urls.Count);

        var cssDir = Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "css");
        foreach (var url in urls)
        {
            var file = url.Split('?', 2)[0];
            Assert.EndsWith(".woff2", file);
            var path = Path.GetFullPath(Path.Combine(cssDir, file));
            Assert.True(File.Exists(path), $"font-face src missing: {url}");
            var magic = File.ReadAllBytes(path).Take(4).ToArray();
            Assert.Equal("wOF2", System.Text.Encoding.ASCII.GetString(magic));
        }
    }

    [Fact]
    public void Font_faces_use_font_display_swap()
    {
        var faces = Regex.Matches(SiteCss, @"@font-face\s*\{([^}]*)\}").Select(m => m.Groups[1].Value);
        Assert.All(faces, body => Assert.Contains("font-display: swap", body));
    }

    [Fact]
    public void Fonts_are_lighter_than_before()
    {
        var files = Directory.GetFiles(FontsDir, "*.woff2");
        Assert.NotEmpty(files);
        var total = files.Sum(f => new FileInfo(f).Length);
        Assert.True(total < 278_544, $"woff2 fonts total {total} bytes, not below the old 278,544-byte TTF");
    }

    [Theory]
    [InlineData("ReadexPro")]
    [InlineData("Cinzel")]
    [InlineData("ReemKufi")]
    [InlineData("JetBrainsMono")]
    public void Each_font_has_its_licence(string family)
    {
        Assert.True(File.Exists(Path.Combine(FontsDir, family + "-Variable.woff2")), $"{family}-Variable.woff2 missing");
        Assert.True(File.Exists(Path.Combine(FontsDir, family + "-OFL.txt")), $"{family}-OFL.txt missing");
    }

    [Fact]
    public void Document_is_dark_and_uses_the_brand_theme_colour()
    {
        var layout = Layout;
        Assert.Contains("data-bs-theme=\"dark\"", layout);
        Assert.Contains("<meta name=\"theme-color\" content=\"@Kingshot_Utils.Controllers.BrandController.ThemeColor\"", layout);
        Assert.DoesNotContain("#1F2D45", layout);
    }

    [Fact]
    public void Every_kc_keyframe_is_used_and_reduced_motion_stops_all()
    {
        var css = SiteCss;
        var keyframes = Regex.Matches(css, @"@keyframes (kc-[\w-]+)").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(8, keyframes.Count);

        foreach (var name in keyframes)
            Assert.Matches($@"animation(-name)?:[^;}}]*\b{name}\b", css);

        var block =
            "@media (prefers-reduced-motion: reduce) { *, *::before, *::after { animation: none !important; transition-duration: 0s !important; } }";
        Assert.Contains(block, Regex.Replace(css, @"\s+", " "));
    }

    [Theory]
    [InlineData("kc-rise")]
    [InlineData("kc-slide")]
    public void Entrance_keyframes_never_start_invisible(string name)
    {
        var css = SiteCss;
        var from = Regex.Match(css, $@"@keyframes {name}\s*\{{\s*from\s*\{{([^}}]*)\}}").Groups[1].Value;
        Assert.NotEmpty(from);
        Assert.Matches(@"opacity:\s*0?\.35\s*;", from);
        Assert.DoesNotMatch(@"opacity:\s*0(\.0+)?\s*;", from);
    }

    [Theory]
    [InlineData("kc-rise")]
    [InlineData("kc-slide")]
    public void Entrances_last_at_most_400_milliseconds(string name)
    {
        var match = Regex.Match(SiteCss, $@"animation:\s*{name}\s+([\d.]+)(ms|s)\b");
        Assert.True(match.Success, $"no animation rule with a duration for {name}");
        var value = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var milliseconds = match.Groups[2].Value == "s" ? value * 1000 : value;
        Assert.True(milliseconds <= 400, $"{name} lasts {milliseconds}ms");
    }

    [Fact]
    public void Disabled_primary_button_lies_flat_without_the_gold_gradient()
    {
        var css = SiteCss;
        var disabled = Regex.Match(css, @"\.btn-primary:disabled,\s*\.btn-primary\.disabled\s*\{([^}]*)\}").Groups[1].Value;
        Assert.NotEmpty(disabled);
        Assert.DoesNotContain("gradient", disabled);
        Assert.Matches(@"background-image:\s*none", disabled);
        Assert.DoesNotMatch(@"\.btn-primary\s*\{[^}]*background-image:\s*linear-gradient", css);
    }

    [Fact]
    public void Danger_button_fill_is_flat_so_dark_ink_keeps_contrast()
    {
        var body = Regex.Match(SiteCss, @"\.kc-btn--danger\s*\{([^}]*)\}").Groups[1].Value;
        Assert.NotEmpty(body);
        Assert.DoesNotContain("gradient", body);
    }

    [Fact]
    public void Slide_entrance_mirrors_under_rtl()
    {
        Assert.Matches(@"\[dir=""?rtl""?\]\s+\.kc-slide\s*\{[^}]*--kc-slide-x", SiteCss);
    }

    [Fact]
    public void Sheen_mirrors_under_rtl()
    {
        Assert.Matches(@"\[dir=""?rtl""?\]\s+\.kc-hero\s*\{[^}]*--kc-sheen-dir:\s*-1\s*;", SiteCss);
    }

    [Fact]
    public void Sheen_keyframes_fade_out_by_the_end_of_the_sweep()
    {
        var body = Regex.Match(SiteCss, @"@keyframes kc-sheen\s*\{(.*?)\n\}", RegexOptions.Singleline).Groups[1].Value;
        Assert.NotEmpty(body);
        var last = Regex.Match(body, @"100%\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"opacity:\s*0\s*;", last);
    }

    [Fact]
    public void Glint_moves_by_transform_not_by_layout_properties()
    {
        var body = Regex.Match(SiteCss, @"@keyframes kc-glint\s*\{(.*?)\n\}", RegexOptions.Singleline).Groups[1].Value;
        Assert.NotEmpty(body);
        Assert.DoesNotContain("inset-inline-start", body);
        Assert.Contains("transform", body);
    }

    private const string BatchOpen = "/* ==== kc batch 1b: lists and page weight ==== */";
    private const string BatchClose = "/* ==== end kc batch 1b ==== */";

    private static string BatchBlock
    {
        get
        {
            var css = SiteCss;
            var start = css.IndexOf(BatchOpen, StringComparison.Ordinal);
            var end = css.IndexOf(BatchClose, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "batch 1b block markers missing or out of order");
            return css[start..(end + BatchClose.Length)];
        }
    }

    /// <summary>A later batch's own marked block (batch 5 is appended after 1b).</summary>
    private static readonly Regex LaterBatch = new(
        @"/\* ==== kc batch \d[^*]*\*/.*?/\* ==== end kc batch [^*]*\*/",
        RegexOptions.Singleline | RegexOptions.Compiled
    );

    [Fact]
    public void Batch_1b_block_is_marked_once_and_later_blocks_are_marked()
    {
        var css = SiteCss;
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(BatchOpen)).Count);
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(BatchClose)).Count);
        // Later batches add their own marked blocks after this one; nothing unmarked may follow it.
        var after = css[(css.IndexOf(BatchClose, StringComparison.Ordinal) + BatchClose.Length)..];
        var unmarked = Regex.Replace(
            after,
            @"/\* ==== kc batch [^*]*==== \*/.*?/\* ==== end kc batch [^*]*==== \*/",
            "",
            RegexOptions.Singleline
        );
        Assert.Empty(unmarked.Trim());
    }

    [Fact]
    public void Pager_links_are_44_pixels_and_show_a_focus_ring()
    {
        var block = BatchBlock;
        var link = Regex.Match(block, @"\.kc-pager-link\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Matches(@"min-block-size:\s*44px\s*;", link);
        Assert.Matches(@"\.kc-pager-link:focus-visible\s*\{[^}]*outline", block);
    }

    [Fact]
    public void Pager_block_uses_tokens_only()
    {
        var block = BatchBlock;
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(", Regex.Replace(block, @"var\([^)]*\)", ""));
    }

    [Fact]
    public void Batch6_block_is_delimited_and_last()
    {
        var css = File.ReadAllText(CssPath);
        var start = css.IndexOf("/* ==== kc batch 6: gifts, watchlist, quiet ==== */", StringComparison.Ordinal);
        var end = css.IndexOf("/* ==== end kc batch 6 ==== */", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
    }

    [Fact]
    public void Gift_code_text_never_wraps_and_cards_share_a_height()
    {
        var css = File.ReadAllText(CssPath);
        var text = Regex.Match(css, @"\.kc-code-text\s*\{[^}]*\}").Value;
        Assert.Contains("white-space: nowrap", text);
        Assert.Contains("var(--kc-len", text);
        Assert.DoesNotContain("overflow-wrap", text);
        Assert.Contains("grid-auto-rows: 1fr", Regex.Match(css, @"\.kc-codes\s*\{[^}]*\}").Value);
    }

    [Fact]
    public void Old_gift_card_rules_are_gone()
    {
        var css = File.ReadAllText(CssPath);
        Assert.DoesNotContain(".giftcode-list", css);
        Assert.DoesNotContain(".giftcode-copy", css);
    }

    [Fact]
    public void Fold_has_reduced_motion_guard()
    {
        var block = BatchBlock;
        Assert.Contains("kc-fold-in", block);
        Assert.Matches(
            @"@media \(prefers-reduced-motion: reduce\)\s*\{[^@]*details\[open\] > \.kc-fold-body\s*\{[^}]*animation:\s*none",
            block
        );
    }

    [Fact]
    public void Fold_panel_has_no_padding_of_its_own()
    {
        // .kc-panel pads 14px and the fold head and body pad again; the folded panel must not add a third layer.
        Assert.Matches(@"\.kc-panel\.kc-fold\s*\{\s*padding:\s*0\s*;?\s*\}", BatchBlock);
    }

    private const string AdminOpen = "/* ==== kc batch 8: admin shell ==== */";
    private const string AdminClose = "/* ==== end kc batch 8 ==== */";

    private static string AdminBlock
    {
        get
        {
            var css = SiteCss;
            var start = css.IndexOf(AdminOpen, StringComparison.Ordinal);
            var end = css.IndexOf(AdminClose, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "batch 8 block markers missing or out of order");
            return css[start..(end + AdminClose.Length)];
        }
    }

    /// <summary>The body of the first top-level rule whose selector is exactly <paramref name="selector"/>.</summary>
    private static string RuleBody(string css, string selector)
    {
        var match = Regex.Match(css, $@"(?m)^{Regex.Escape(selector)}\s*\{{([^}}]*)\}}");
        Assert.True(match.Success, $"no rule for {selector}");
        return match.Groups[1].Value;
    }

    /// <summary>The body of the <c>@media</c> block whose query starts with <paramref name="query"/>, brace-counted.</summary>
    private static string MediaBody(string css, string query)
    {
        var start = css.IndexOf("@media " + query, StringComparison.Ordinal);
        Assert.True(start >= 0, $"no @media {query} block");
        var open = css.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{')
                depth++;
            else if (css[i] == '}' && --depth == 0)
                return css[(open + 1)..i];
        }
        throw new InvalidOperationException("unclosed @media block");
    }

    [Fact]
    public void Fill_bars_are_not_pale_blue()
    {
        var css = SiteCss;
        foreach (var selector in new[] { ".fill-bar", ".col-chart-bar", ".rank-bar" })
        {
            var body = RuleBody(css, selector);
            Assert.Contains("var(--ks-gold)", body);
            Assert.DoesNotContain("--ks-wool-woad", body);
            Assert.DoesNotContain("--ks-info", body);
            Assert.DoesNotContain("--ks-series-1", body);
        }
        Assert.Contains("var(--ks-ember)", RuleBody(css, ".fill--high .fill-bar"));
        Assert.Contains("var(--ks-enemy)", RuleBody(css, ".fill--full .fill-bar"));
    }

    [Fact]
    public void Admin_batch_block_is_delimited()
    {
        var css = SiteCss;
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(AdminOpen)).Count);
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(AdminClose)).Count);
        // Later batches append their own marked blocks after this one; nothing unmarked may follow it.
        var after = css[(css.IndexOf(AdminClose, StringComparison.Ordinal) + AdminClose.Length)..];
        Assert.Empty(Regex.Replace(after, @"/\* ==== kc batch [^*]*==== \*/.*?/\* ==== end kc batch [^*]*==== \*/", "", RegexOptions.Singleline).Trim());
    }

    [Fact]
    public void Old_admin_tab_rules_are_gone()
    {
        var css = SiteCss;
        Assert.DoesNotContain(".admin-cats", css);
        Assert.DoesNotContain(".admin-pane-stack", css);
        Assert.DoesNotContain(".tab-pane", css);
    }

    [Fact]
    public void Admin_shell_is_hidden_and_shown_by_breakpoint()
    {
        var block = AdminBlock;
        var wide = MediaBody(block, "(min-width: 992px)");
        Assert.Matches(@"\.admin-rail\s*\{[^}]*display:\s*none", block.Replace(wide, ""));
        Assert.Matches(@"\.admin-rail\s*\{[^}]*display:\s*(block|flex|grid)", wide);
        Assert.Matches(@"\.admin-sheet\s*\{[^}]*display:\s*none", wide);
        Assert.Matches(@"grid-template-columns:\s*15rem minmax\(0, 1fr\)", block);
    }

    [Fact]
    public void Admin_base_rail_and_sheet_rules_come_before_the_breakpoint_query()
    {
        // Same specificity: a base rule after the query would override the query at every width.
        var block = AdminBlock;
        var query = block.IndexOf("@media (min-width: 992px)", StringComparison.Ordinal);
        Assert.True(query > 0, "no 992px query");
        var railBase = Regex.Match(block, @"\.admin-rail\s*\{\s*display:\s*none").Index;
        var sheetBase = Regex.Match(block, @"\.admin-sheet\s*\{\s*display:\s*block").Index;
        Assert.True(railBase > 0 && railBase < query, "base .admin-rail { display: none } must precede the 992px query");
        Assert.True(sheetBase > 0 && sheetBase < query, "base .admin-sheet { display: block } must precede the 992px query");
    }

    [Fact]
    public void Actionbar_sits_above_the_tab_bar_only_where_the_tab_bar_shows()
    {
        var block = AdminBlock;
        var phone = Regex.Match(block, @"\.admin-actionbar\s*\{[^}]*inset-block-end:\s*calc\(var\(--ks-tabbar-h\)").Success;
        Assert.True(phone, "phone offset must clear the tab bar");
        var desktop = "(min-width: 1200px)";
        Assert.Matches(@"\.tabbar\s*\{[^}]*display:\s*none", MediaBody(SiteCss, desktop));
        var wide = MediaBody(block, desktop);
        Assert.Matches(@"\.admin-actionbar\s*\{[^}]*inset-block-end:\s*12px", wide);
    }

    private const string KvkOpen = "/* ==== kc batch 4: kvk ==== */";
    private const string KvkClose = "/* ==== end kc batch 4 ==== */";

    private static string KvkBlock
    {
        get
        {
            var css = SiteCss;
            var start = css.IndexOf(KvkOpen, StringComparison.Ordinal);
            var end = css.IndexOf(KvkClose, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "batch 4 block markers missing or out of order");
            return css[start..(end + KvkClose.Length)];
        }
    }

    [Theory]
    [InlineData(".kvk-sides")]
    [InlineData(".h2h-names")]
    [InlineData(".h2h-row")]
    public void Kvk_side_rows_are_ltr_so_home_sits_left_in_both_languages(string selector)
    {
        // The split bar and the prep scores are LTR; these rows must match, or home flips to the right under Arabic.
        Assert.Contains("direction: ltr;", RuleBody(KvkBlock, selector));
    }

    [Fact]
    public void Kvk_block_uses_tokens_only()
    {
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(", Regex.Replace(KvkBlock, @"var\([^)]*\)", ""));
    }

    [Fact]
    public void Admin_block_uses_tokens_only()
    {
        var block = AdminBlock;
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(", Regex.Replace(block, @"var\([^)]*\)", ""));
    }

    private const string Batch2Open = "/* ==== kc batch 2: home ==== */";
    private const string Batch2Close = "/* ==== end kc batch 2 ==== */";

    private static string Batch2Block
    {
        get
        {
            var css = SiteCss;
            var start = css.IndexOf(Batch2Open, StringComparison.Ordinal);
            var end = css.IndexOf(Batch2Close, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "site.css has no kc batch 2 block");
            return css[start..(end + Batch2Close.Length)];
        }
    }

    /// <summary>Every Razor view in Views/Home, as one string.</summary>
    private static string HomeViews =>
        string.Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "Kingshot-Utils", "Views", "Home"), "*.cshtml").Select(File.ReadAllText));

    /// <summary>Every Razor view, as one string.</summary>
    private static string AllViews =>
        string.Concat(
            Directory.GetFiles(Path.Combine(RepoRoot(), "Kingshot-Utils", "Views"), "*.cshtml", SearchOption.AllDirectories).Select(File.ReadAllText)
        );

    private static bool HasSelector(string css, string className) => Regex.IsMatch(css, Regex.Escape("." + className) + @"(?![\w-])");

    [Fact]
    public void Batch_2_block_exists_once_and_is_followed_only_by_delimited_batches()
    {
        var css = SiteCss;
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(Batch2Open)).Count);
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(Batch2Close)).Count);
        var after = css[(css.IndexOf(Batch2Close, StringComparison.Ordinal) + Batch2Close.Length)..];
        Assert.Empty(Regex.Replace(after, @"/\* ==== kc batch [^*]*==== \*/.*?/\* ==== end kc batch [^*]*==== \*/", "", RegexOptions.Singleline).Trim());
    }

    [Fact]
    public void No_selector_for_removed_home_markup()
    {
        var css = SiteCss;
        // .home-day is matched without its -mark suffix: the KvK result shape keeps .home-day-mark.
        string[] removed =
        [
            @"\.home-vs", @"\.home-days", @"\.home-day(?!-mark)", @"\.home-events?", @"\.home-quick", @"\.home-grid",
            @"\.home-split", @"\.home-block--calendar",
        ];
        foreach (var pattern in removed)
            Assert.DoesNotMatch(pattern, css);
    }

    [Fact]
    public void Every_home_selector_in_site_css_is_used_by_a_view()
    {
        var views = AllViews;
        var unused = Regex.Matches(SiteCss, @"\.(home-[\w-]+)")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .Where(name => !Regex.IsMatch(views, @"(?<![\w-])" + Regex.Escape(name) + @"(?![\w-])"))
            .ToList();
        Assert.Empty(unused);
    }

    [Fact]
    public void Every_kc_class_used_in_home_views_has_a_rule()
    {
        var css = SiteCss;
        var tokens = Regex.Matches(HomeViews, "class=\"([^\"]*)\"")
            .SelectMany(m => m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(t => t.StartsWith("kc-", StringComparison.Ordinal) && !t.Contains('@'))
            .Distinct()
            .ToList();
        Assert.NotEmpty(tokens);
        Assert.Empty(tokens.Where(t => !HasSelector(css, t)));
    }

    [Fact]
    public void Dynamic_home_class_variants_have_rules()
    {
        var css = SiteCss;
        string[] names =
        [
            "kc-tile--gold", "kc-tile--ember", "kc-tile--sage", "kc-tile--crimson", "kc-tile--violet", "kc-tile--teal",
            "kc-feed-icon--win", "kc-feed-icon--ember", "kc-feed-icon--info",
            "kc-day--soon", "kc-day--inprogress", "kc-day--ended", "kc-day--win", "kc-day--loss", "kc-day--tie",
        ];
        Assert.Empty(names.Where(n => !HasSelector(css, n)));
    }

    [Fact]
    public void Batch_2_block_uses_tokens_and_logical_properties_only()
    {
        var code = Regex.Replace(Batch2Block, @"/\*.*?\*/", "", RegexOptions.Singleline);
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\bhsla?\(", Regex.Replace(code, @"var\([^)]*\)", ""));
        Assert.DoesNotMatch(@"\b(margin|padding|border|inset)-(left|right)\b|\b(left|right)\s*:", code);
    }

    [Fact]
    public void Batch_2_block_stops_motion_under_reduced_motion()
    {
        Assert.Matches(@"@media \(prefers-reduced-motion: reduce\)\s*\{[\s\S]*?animation:\s*none", Batch2Block);
    }
    private const string Batch3Open = "/* ==== kc batch 3: scout ==== */";
    private const string Batch3Close = "/* ==== end kc batch 3 ==== */";

    private static string Batch3Block
    {
        get
        {
            var css = SiteCss;
            var start = css.IndexOf(Batch3Open, StringComparison.Ordinal);
            var end = css.IndexOf(Batch3Close, StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start, "batch 3 block markers missing or out of order");
            return css[start..(end + Batch3Close.Length)];
        }
    }

    [Fact]
    public void Batch3_block_is_delimited_and_at_the_end()
    {
        var css = SiteCss;
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(Batch3Open)).Count);
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(Batch3Close)).Count);
        Assert.True(css.IndexOf(Batch3Open, StringComparison.Ordinal) < css.IndexOf(Batch3Close, StringComparison.Ordinal));
        var after = css[(css.IndexOf(Batch3Close, StringComparison.Ordinal) + Batch3Close.Length)..];
        // Only other batch blocks may follow the scout block.
        Assert.DoesNotMatch(@"/\* ==== (?!kc batch |end kc batch )", after);
    }

    [Fact]
    public void Batch3_block_has_no_raw_colours()
    {
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b|\brgba?\(|\bhsla?\(", Regex.Replace(Batch3Block, @"var\([^)]*\)", ""));
    }

    [Fact]
    public void Batch3_motion_stops_under_reduced_motion()
    {
        var names = Regex.Matches(Batch3Block, @"@keyframes ([\w-]+)").Select(m => m.Groups[1].Value).ToList();
        Assert.All(names, name => Assert.Matches(@"^(kc|sc)-", name));

        var global =
            "@media (prefers-reduced-motion: reduce) { *, *::before, *::after { animation: none !important; transition-duration: 0s !important; } }";
        var normalized = Regex.Replace(SiteCss, @"\s+", " ");
        var rule = normalized.IndexOf(global, StringComparison.Ordinal);
        Assert.True(rule >= 0, "the global reduced-motion rule is missing");
        Assert.True(
            rule < normalized.IndexOf(Batch3Close, StringComparison.Ordinal),
            "the global reduced-motion rule must precede the end of the file"
        );
    }

    [Fact]
    public void Scout_row_name_is_a_44px_flex_target()
    {
        var body = Regex.Match(Batch3Block, @"\.sc-row-name\s*\{([^}]*)\}").Groups[1].Value;
        Assert.NotEmpty(body);
        Assert.Matches(@"display:\s*flex\s*;", body);
        Assert.Matches(@"align-items:\s*center\s*;", body);
        Assert.Matches(@"min-block-size:\s*44px\s*;", body);
    }
}
