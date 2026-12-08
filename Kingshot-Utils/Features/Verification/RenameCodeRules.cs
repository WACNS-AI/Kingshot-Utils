using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Verification;

/// <summary>The pure parts of the rename check: the code, how a name and a code are compared, and what an answer from game data means.</summary>
public static class RenameCodeRules
{
    /// <summary>A new code over the claim alphabet (no 0, O, 1, I or L), <paramref name="length"/> characters.</summary>
    public static string NewCode(int length) => RandomNumberGenerator.GetString(GovernorClaimStore.CodeAlphabet, length);

    /// <summary>
    /// The text compared: Unicode NFKC (so a full-width letter equals its plain form), spaces, punctuation and other separators removed,
    /// upper-cased with the invariant culture. A name such as "Raven K7-M2" holds the code "K7M2".
    /// </summary>
    public static string Normalise(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormKC))
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToUpperInvariant(c));
        return sb.ToString();
    }

    /// <summary>True when the name, normalised, holds the code, normalised. An empty code never matches.</summary>
    public static bool NameHoldsCode(string? name, string code)
    {
        var c = Normalise(code);
        return c.Length > 0 && Normalise(name).Contains(c, StringComparison.Ordinal);
    }

    /// <summary>
    /// What one answer from game data means for an open attempt. <paramref name="idMatches"/>: the answer is about the governor of the attempt.
    /// <paramref name="fresh"/> and <paramref name="cachedAtUtc"/> come from the answer; data cached before the attempt began cannot hold
    /// a code that was only just issued, so it is "not fresh" rather than "name missing".
    /// </summary>
    public static string? Judge(MightPulseStatus status, bool idMatches, string? name, string code, bool? fresh, DateTime? cachedAtUtc, DateTime attemptCreatedUtc, out bool passed)
    {
        passed = false;
        switch (status)
        {
            case MightPulseStatus.Ok:
                if (!idMatches)
                    return AttemptResults.NotFound;
                if (NameHoldsCode(name, code))
                {
                    passed = true;
                    return null;
                }

                return fresh == false && cachedAtUtc is { } at && at < attemptCreatedUtc ? AttemptResults.NotFresh : AttemptResults.NameMissing;
            case MightPulseStatus.NotFound:
                return AttemptResults.NotFound;
            default:
                return AttemptResults.ApiDown;
        }
    }

    /// <summary>Whole minutes (rounded up, at least 1) until <paramref name="untilUtc"/>.</summary>
    public static int MinutesUntil(DateTime untilUtc, DateTime nowUtc) => Math.Max(1, (int)Math.Ceiling((untilUtc - nowUtc).TotalMinutes));

    public static string Invariant(long n) => n.ToString(CultureInfo.InvariantCulture);
}
