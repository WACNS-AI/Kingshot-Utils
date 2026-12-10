using System.Globalization;
using Kingshot_Utils.Features.ShareChat;

namespace Kingshot_Utils.Tests.ShareChat;

/// <summary>The "Copy for chat" formatter and its time text: pure functions, no database.</summary>
public sealed class ChatFormatterTests
{
    private const string Url = "https://example.test/gift-codes";
    private const string Site = "Kingdom Command";
    private const string More = "… and {0} more, see {1}";

    private static readonly DateTime At = new(2026, 12, 6, 18, 0, 0, DateTimeKind.Utc);

    private static ChatContext Context(string culture = "en") => new(culture, ["UTC"], Site, "https://example.test");

    private static ChatFormatOptions Options(int max = 3500, bool suppress = true) => new(max, suppress, More);

    private static ChatDoc CodesDoc() => new("Active gift codes", [new ChatBlock(ChatBlockKind.Code, null, ["ALPHA1", "BRAVO2"])], Url);

    [Theory]
    [InlineData("whatsapp", ChatFormat.WhatsApp)]
    [InlineData("Telegram", ChatFormat.Telegram)]
    [InlineData("LINE", ChatFormat.Line)]
    [InlineData(" kakao ", ChatFormat.Kakao)]
    [InlineData("plain", ChatFormat.Plain)]
    [InlineData("Discord", ChatFormat.Discord)]
    public void Format_tokens_parse_case_insensitively_and_round_trip(string token, ChatFormat expected)
    {
        Assert.True(ChatFormats.TryParse(token, out var format));
        Assert.Equal(expected, format);
        Assert.Equal(ChatFormats.Token(expected), ChatFormats.Token(format));
    }

    [Theory]
    [InlineData("")]
    [InlineData("signal")]
    [InlineData(null)]
    public void Unknown_format_tokens_do_not_parse(string? token) => Assert.False(ChatFormats.TryParse(token, out _));

    [Fact]
    public void Whatsapp_uses_single_star_bold_code_fence_and_italic_footer()
    {
        var text = ChatFormatter.Render(CodesDoc(), ChatFormat.WhatsApp, Context(), Options());

        Assert.StartsWith("*Active gift codes*", text, StringComparison.Ordinal);
        Assert.Contains("```\nALPHA1\nBRAVO2\n```", text, StringComparison.Ordinal);
        Assert.Contains("_Kingdom Command_", text, StringComparison.Ordinal);
        Assert.EndsWith(Url, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Discord_uses_double_star_bold_and_angle_links_when_embeds_are_suppressed()
    {
        var doc = new ChatDoc("Codes", [new ChatBlock(ChatBlockKind.List, null, ["one"])], Url);

        var suppressed = ChatFormatter.Render(doc, ChatFormat.Discord, Context(), Options(suppress: true));
        Assert.StartsWith("**Codes**", suppressed, StringComparison.Ordinal);
        Assert.Contains("- one", suppressed, StringComparison.Ordinal);
        Assert.EndsWith($"<{Url}>", suppressed, StringComparison.Ordinal);

        var open = ChatFormatter.Render(doc, ChatFormat.Discord, Context(), Options(suppress: false));
        Assert.EndsWith(Url, open, StringComparison.Ordinal);
        Assert.DoesNotContain("<https://", open, StringComparison.Ordinal);
    }

    [Fact]
    public void Discord_writes_a_time_as_a_unix_timestamp_tag()
    {
        var doc = new ChatDoc("Hunt", [new ChatBlock(ChatBlockKind.TimeLine, null, []) { AtUtc = At }], Url);

        var text = ChatFormatter.Render(doc, ChatFormat.Discord, Context(), Options());

        var unix = new DateTimeOffset(At).ToUnixTimeSeconds();
        Assert.Contains($"<t:{unix}:F>", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ChatFormat.Line)]
    [InlineData(ChatFormat.Kakao)]
    [InlineData(ChatFormat.Plain)]
    public void Plain_text_formats_have_no_markdown_characters(ChatFormat format)
    {
        var doc = new ChatDoc("Codes", [new ChatBlock(ChatBlockKind.List, "Today", ["one", "two"])], Url);

        var text = ChatFormatter.Render(doc, format, Context(), Options());

        Assert.DoesNotContain("*", text, StringComparison.Ordinal);
        Assert.DoesNotContain("_", text, StringComparison.Ordinal);
        Assert.DoesNotContain("```", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Line_puts_a_24_character_divider_under_the_title_and_uses_its_list_marker()
    {
        var doc = new ChatDoc("Codes", [new ChatBlock(ChatBlockKind.List, null, ["one"])], Url);

        var lines = ChatFormatter.Render(doc, ChatFormat.Line, Context(), Options()).Split('\n');

        Assert.Equal("Codes", lines[0]);
        Assert.Equal(new string('—', 24), lines[1]);
        Assert.Contains("・one", lines);
    }

    [Fact]
    public void Arabic_lines_start_with_a_right_to_left_mark_but_codes_do_not()
    {
        var doc = new ChatDoc("أكواد", [new ChatBlock(ChatBlockKind.Code, null, ["ALPHA1"])], Url);

        var text = ChatFormatter.Render(doc, ChatFormat.Plain, Context("ar"), Options());
        var lines = text.Split('\n');

        Assert.StartsWith("‏أكواد", lines[0], StringComparison.Ordinal);
        Assert.Contains("ALPHA1", lines);
        Assert.DoesNotContain("‏ALPHA1", lines);
    }

    [Fact]
    public void Arabic_whatsapp_keeps_the_code_fence_on_its_own_line()
    {
        var text = ChatFormatter.Render(CodesDoc(), ChatFormat.WhatsApp, Context("ar"), Options());

        Assert.Contains("\n```\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("‏```", text, StringComparison.Ordinal);
    }

    [Fact]
    public void English_lines_carry_no_right_to_left_mark()
    {
        var text = ChatFormatter.Render(CodesDoc(), ChatFormat.Plain, Context("en"), Options());

        Assert.DoesNotContain('‏', text);
    }

    [Fact]
    public void A_text_longer_than_the_limit_is_cut_at_a_line_with_a_count_and_the_link()
    {
        var lines = Enumerable.Range(1, 200).Select(i => $"CODE{i:D4}").ToList();
        var doc = new ChatDoc("Many", [new ChatBlock(ChatBlockKind.Code, null, lines)], Url);

        var text = ChatFormatter.Render(doc, ChatFormat.Plain, Context(), Options(max: 400));

        Assert.True(text.Length <= 400, $"length {text.Length}");
        Assert.Contains("CODE0001", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CODE0200", text, StringComparison.Ordinal);
        Assert.Contains($"… and {CountOmitted(text)} more, see {Url}", text, StringComparison.Ordinal);
        Assert.EndsWith(Site, text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_text_within_the_limit_is_returned_whole()
    {
        var text = ChatFormatter.Render(CodesDoc(), ChatFormat.Plain, Context(), Options(max: 3500));

        Assert.DoesNotContain("more, see", text, StringComparison.Ordinal);
        Assert.Contains("ALPHA1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Time_line_shows_utc_and_the_context_zone_and_resolves_zone_names_to_cities()
    {
        var expected = At.ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture) + " UTC";

        Assert.Equal(expected, ChatTime.Line(At, ["UTC"]));
        Assert.Equal(expected, ChatTime.Line(At, ["UTC", "utc", "Etc/UTC"]));
        Assert.Equal("Cairo", ChatTime.CityName("Africa/Cairo"));
        Assert.Equal("Kuala Lumpur", ChatTime.CityName("Asia/Kuala_Lumpur"));
    }

    [Fact]
    public void A_zone_that_does_not_resolve_is_left_out_of_the_time_line()
    {
        Assert.False(ChatTime.TryZone("Not/A_Zone", out _));

        var line = ChatTime.Line(At, ["UTC", "Not/A_Zone"]);

        Assert.DoesNotContain("Zone", line, StringComparison.Ordinal);
        Assert.DoesNotContain("·", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Unix_time_is_seconds_since_the_epoch_in_utc()
    {
        Assert.Equal(new DateTimeOffset(At).ToUnixTimeSeconds(), ChatTime.Unix(At));
        Assert.Equal(ChatTime.Unix(At), ChatTime.Unix(DateTime.SpecifyKind(At, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void Whatsapp_cut_closes_the_code_block_keeps_the_site_name_last_and_counts_only_codes()
    {
        var codes = Enumerable.Range(1, 300).Select(i => $"CODE{i:D4}").ToList();
        var doc = new ChatDoc("Many", [new ChatBlock(ChatBlockKind.Code, null, codes)], Url);

        var text = ChatFormatter.Render(doc, ChatFormat.WhatsApp, Context(), Options(max: 600));

        Assert.True(text.Length <= 600, $"length {text.Length}");
        var lines = text.Split('\n');
        Assert.Equal(0, lines.Count(line => line == "```") % 2);
        Assert.Equal("_Kingdom Command_", lines[^1]);
        var kept = lines.Count(line => line.StartsWith("CODE", StringComparison.Ordinal));
        Assert.Contains($"… and {codes.Count - kept} more, see {Url}", text, StringComparison.Ordinal);
    }

    /// <summary>The count the suffix wrote: the number after "and " in the cut text.</summary>
    private static int CountOmitted(string text)
    {
        var marker = text.LastIndexOf("… and ", StringComparison.Ordinal);
        var rest = text[(marker + "… and ".Length)..];
        return int.Parse(rest[..rest.IndexOf(' ')], CultureInfo.InvariantCulture);
    }
    [Fact]
    public void Telegram_uses_double_star_bold_double_underscore_italic_and_a_code_block()
    {
        var text = ChatFormatter.Render(CodesDoc(), ChatFormat.Telegram, Context(), Options());

        Assert.StartsWith("**Active gift codes**", text, StringComparison.Ordinal);
        Assert.Contains("```\nALPHA1\nBRAVO2\n```", text, StringComparison.Ordinal);
        Assert.Contains("__" + Site + "__", text, StringComparison.Ordinal);
        Assert.EndsWith(Url, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Discord_text_from_players_cannot_ping_anyone()
    {
        var doc = new ChatDoc("Lineup @here", [new ChatBlock(ChatBlockKind.List, "@everyone", ["<@&123> captain", "Bob"])], Url);

        var text = ChatFormatter.Render(doc, ChatFormat.Discord, Context(), Options());

        Assert.DoesNotContain("@everyone", text, StringComparison.Ordinal);
        Assert.DoesNotContain("@here", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<@&", text, StringComparison.Ordinal);
        Assert.Contains("@\u200Beveryone", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Other_formats_keep_an_at_sign_as_written()
    {
        var doc = new ChatDoc("Team @here", [], Url);

        var text = ChatFormatter.Render(doc, ChatFormat.WhatsApp, Context(), Options());

        Assert.Contains("*Team @here*", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_format_has_a_length_setting_and_discord_defaults_under_its_2000_character_limit()
    {
        var defs = ChatShareSettings.Definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);
        foreach (var format in Enum.GetValues<ChatFormat>())
            Assert.True(defs.ContainsKey(ChatShareSettings.MaxLength(format).Key), ChatFormats.Token(format));
        Assert.Equal(2000, Convert.ToInt32(defs["share.chat.max_length.discord"].Default, CultureInfo.InvariantCulture));
        Assert.Equal(ChatFormats.AllTokens.Count, Enum.GetValues<ChatFormat>().Length);
    }
}
