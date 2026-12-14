using System.Globalization;
using Kingshot_Utils.Features.FeatureUse;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Feedback;

public enum NoteResult
{
    Saved,
    Empty,
    TooLong,
    LimitReached,
    NoAccount,
}

/// <summary>A verdict kind whose useful share is under the owner's mark, with the settings that could change it.</summary>
public sealed record FeedbackSuggestion(VerdictFeedbackRow Row, IReadOnlyList<string> SettingKeys);

/// <summary>
/// The rules of the two feedback features. Votes are checked against the closed lists of <see cref="FeedbackCatalog"/> and the configured
/// languages and stored as counters; notes are trimmed, limited by the catalog settings and stored with the account, the language and
/// the catalog page they were written from (never a path or a query string).
/// </summary>
public sealed class FeedbackService(VerdictFeedbackStore votes, UserFeedbackStore notes, ISettings settings, SafeSiteSettings site, TimeProvider time)
{
    /// <summary>The configured language that matches the visitor's current UI culture, or null when the site does not offer it.</summary>
    public async Task<string?> LanguageAsync(CancellationToken ct)
    {
        var current = CultureInfo.CurrentUICulture;
        var enabled = SiteCultures.Enabled(await site.GetAsync(ct).ConfigureAwait(false));
        return (enabled.FirstOrDefault(c => c.Name == current.Name) ?? enabled.FirstOrDefault(c => c.TwoLetterISOLanguageName == current.TwoLetterISOLanguageName))?.Name;
    }

    /// <summary>Stores one vote. False when the page kind, the verdict kind or the language is not in the closed lists (nothing is stored).</summary>
    public async Task<bool> SubmitVerdictAsync(string? surface, string? key, bool useful, CancellationToken ct)
    {
        if (!FeedbackCatalog.IsKnown(surface, key) || await LanguageAsync(ct).ConfigureAwait(false) is not { } lang)
            return false;
        await votes.RecordAsync(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), surface!, key!, lang, useful, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The verdict kinds with at least <c>feedback.verdict.min_votes</c> votes in the last <c>feedback.verdict.window_days</c> days and a useful share under
    /// <c>feedback.verdict.low_useful_percent</c>, worst first. Advice only: nothing is switched off or changed by it.
    /// </summary>
    public async Task<IReadOnlyList<FeedbackSuggestion>> SuggestionsAsync(IReadOnlyList<VerdictFeedbackRow> rows, CancellationToken ct)
    {
        await Task.CompletedTask;
        var o = FeedbackOptions.From(settings);
        return rows.Where(r => r.Votes >= o.MinVotes && r.UsefulPercent < o.LowUsefulPercent)
            .OrderBy(r => r.UsefulPercent)
            .ThenByDescending(r => r.Votes)
            .Select(r => new FeedbackSuggestion(r, FeedbackCatalog.SettingsFor(r.VerdictKey)))
            .ToList();
    }

    public async Task<IReadOnlyList<VerdictFeedbackRow>> ReportAsync(CancellationToken ct)
    {
        var o = FeedbackOptions.From(settings);
        var from = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(-(o.WindowDays - 1));
        return await votes.SummaryAsync(from, ct).ConfigureAwait(false);
    }

    /// <summary>Normalises a note: line breaks as <c>\n</c>, control characters out, ends trimmed.</summary>
    public static string Clean(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return "";
        var text = message.Replace("\r\n", "\n").Replace('\r', '\n');
        return new string(text.Where(c => c == '\n' || c == '\t' || !char.IsControl(c)).ToArray()).Trim();
    }

    /// <summary>The catalog key of the page the note was written from, or null (a path is never stored, only the key of a known page).</summary>
    public static string? PageKey(string? from) =>
        string.IsNullOrWhiteSpace(from) || !from.StartsWith('/') || from.StartsWith("//", StringComparison.Ordinal) ? null : FeatureUseClassifier.Feature(from.Split('?', '#')[0]);

    public async Task<NoteResult> SubmitNoteAsync(long? userId, string? message, string? from, CancellationToken ct)
    {
        if (userId is not { } id)
            return NoteResult.NoAccount;
        var o = FeedbackOptions.From(settings);
        var text = Clean(message);
        if (text.Length == 0)
            return NoteResult.Empty;
        if (new StringInfo(text).LengthInTextElements > o.NotesMaxLength || text.Length > o.NotesMaxLength * 4)
            return NoteResult.TooLong;
        var now = time.GetUtcNow().UtcDateTime;
        var lang = await LanguageAsync(ct).ConfigureAwait(false) ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        // The count and the insert run under a lock on the account row, so parallel posts from one account cannot all read "under the limit".
        return await notes.TryAddWithinLimitAsync(id, now, now.AddDays(-1), o.NotesPerDay, lang, PageKey(from), text, ct).ConfigureAwait(false)
            ? NoteResult.Saved
            : NoteResult.LimitReached;
    }

    /// <summary>The daily purge: old vote days and old notes, by the keep-days settings.</summary>
    public async Task PurgeAsync(CancellationToken ct)
    {
        var o = FeedbackOptions.From(settings);
        var now = time.GetUtcNow().UtcDateTime;
        await votes.PurgeAsync(DateOnly.FromDateTime(now).AddDays(-o.VerdictKeepDays), ct).ConfigureAwait(false);
        await notes.PurgeAsync(now.AddDays(-o.NotesKeepDays), ct).ConfigureAwait(false);
    }
}
