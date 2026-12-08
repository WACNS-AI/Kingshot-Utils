using System.Globalization;

namespace Kingshot_Utils.Localization.Audit;

/// <summary>The kinds of problem a text can have in a language. <see cref="SameAsDefault"/> is information only: it is not counted as a problem.</summary>
public static class AuditProblems
{
    public const string Missing = "missing";
    public const string Blank = "blank";
    public const string PlaceholderMismatch = "placeholder-mismatch";
    public const string PluralIncomplete = "plural-incomplete";
    public const string SameAsDefault = "same-as-default";

    public static readonly IReadOnlyList<string> All = [Missing, Blank, PlaceholderMismatch, PluralIncomplete, SameAsDefault];

    public static bool IsInfo(string problem) => problem == SameAsDefault;
}

/// <summary>One text that needs attention in one language: where it lives, what is wrong, and where to fix it.</summary>
/// <param name="Culture">The culture name as enabled (for example <c>ar</c>).</param>
/// <param name="Href">The admin page that edits it, or null for a file (the resource files).</param>
/// <param name="DefaultText">The text in the default language, the hand-off to a translator.</param>
public sealed record MissingText(string SourceKey, string Item, string Culture, string Problem, string? Href, string? DefaultText = null)
{
    public bool IsInfo => AuditProblems.IsInfo(Problem);
}

/// <summary>A row of the matrix: a source and the resource key of its name.</summary>
public sealed record AuditSource(string Key, string LabelKey);

/// <summary>Everything one audit run found. <see cref="Cultures"/> is every enabled culture, the default first.</summary>
public sealed record AuditResult(
    IReadOnlyList<string> Cultures,
    string DefaultCulture,
    IReadOnlyList<AuditSource> Sources,
    IReadOnlyList<MissingText> Problems,
    IReadOnlyList<string> CulturesWithoutResx,
    DateTime AtUtc
)
{
    /// <summary>Problems (not information) of a source in a culture.</summary>
    public int Count(string sourceKey, string culture) => Problems.Count(p => p.SourceKey == sourceKey && p.Culture == culture && !p.IsInfo);

    /// <summary>Texts of a source in a culture that equal the default language (information only).</summary>
    public int Info(string sourceKey, string culture) => Problems.Count(p => p.SourceKey == sourceKey && p.Culture == culture && p.IsInfo);

    /// <summary>Missing or blank texts in a culture over all sources: what the K1 queue shows.</summary>
    public int MissingOrBlank(string culture) =>
        Problems.Count(p => p.Culture == culture && p.Problem is AuditProblems.Missing or AuditProblems.Blank);
}

/// <summary>Stored per-language text that a feature owns (event type names, changelog entries, notification templates, game data names).</summary>
public interface ILocalizedTextSource
{
    /// <summary>A short id for the source: <c>eventtypes</c>, <c>changelog</c>.</summary>
    string SourceKey { get; }

    /// <summary>The resource key of the name shown in the matrix row.</summary>
    string LabelKey { get; }

    /// <summary>The texts that are missing or wrong in each non-default culture of <paramref name="enabled"/>.</summary>
    Task<IReadOnlyList<MissingText>> FindMissingAsync(IReadOnlyList<CultureInfo> enabled, CultureInfo defaultCulture, CancellationToken ct);
}

public interface ILocalizationAudit
{
    /// <summary>Every source, cached for <c>i18n.audit.cache_minutes</c>.</summary>
    Task<AuditResult> RunAsync(CancellationToken ct = default);

    /// <summary>Missing and blank texts per enabled culture, for the queue.</summary>
    Task<IReadOnlyDictionary<string, int>> CountProblemsAsync(CancellationToken ct = default);

    /// <summary>Forgets the cached result (after the owner changed a language or a setting).</summary>
    void Invalidate();
}
