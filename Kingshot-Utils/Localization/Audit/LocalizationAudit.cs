using System.Globalization;
using System.Text;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Localization.Audit;

/// <summary>Runs every <see cref="ILocalizedTextSource"/> and caches the result for <c>i18n.audit.cache_minutes</c>. A source that fails is logged and left out; the others still show.</summary>
public sealed class LocalizationAudit(
    IEnumerable<ILocalizedTextSource> sources,
    ISiteSettingsService site,
    ISettings settings,
    TimeProvider clock,
    ILogger<LocalizationAudit> logger
) : ILocalizationAudit
{
    private readonly ILocalizedTextSource[] _sources = sources.ToArray();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Cached? _cached;

    private sealed record Cached(AuditResult Result, DateTimeOffset ExpiresAt, SiteSettings Settings);

    public async Task<AuditResult> RunAsync(CancellationToken ct = default)
    {
        var s = await site.GetAsync(ct);
        var now = clock.GetUtcNow();
        if (_cached is { } c && c.ExpiresAt > now && ReferenceEquals(c.Settings, s))
            return c.Result;

        await _gate.WaitAsync(ct);
        try
        {
            if (_cached is { } c2 && c2.ExpiresAt > clock.GetUtcNow() && ReferenceEquals(c2.Settings, s))
                return c2.Result;

            var minutes = await settings.GetAsync(I18nSettings.AuditCacheMinutes, ct);
            var enabled = SiteCultures.Enabled(s);
            var def = SiteCultures.Default(s, enabled);
            var problems = new List<MissingText>();
            var rows = new List<AuditSource>();
            foreach (var source in _sources)
            {
                try
                {
                    problems.AddRange(await source.FindMissingAsync(enabled, def, ct));
                    rows.Add(new AuditSource(source.SourceKey, source.LabelKey));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "The language audit could not read source {Source}", source.SourceKey);
                }
            }

            var cultures = enabled.Select(e => e.Name).OrderBy(n => n == def.Name ? 0 : 1).ToList();
            var result = new AuditResult(cultures, def.Name, rows, problems, ResxTextSource.WithoutFile(enabled), clock.GetUtcNow().UtcDateTime);
            _cached = new Cached(result, clock.GetUtcNow().AddMinutes(minutes), s);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, int>> CountProblemsAsync(CancellationToken ct = default)
    {
        var r = await RunAsync(ct);
        return r.Cultures.Where(c => c != r.DefaultCulture).ToDictionary(c => c, r.MissingOrBlank, StringComparer.Ordinal);
    }

    public void Invalidate() => _cached = null;

    /// <summary>The hand-off to translators: one line per missing or blank text, <c>key, default text, language</c>, with quotes doubled and a byte order mark so Excel reads it as UTF-8.</summary>
    public static string ToCsv(AuditResult result, string? culture = null)
    {
        var sb = new StringBuilder("\uFEFF").Append("key,default text,language\r\n");
        foreach (var p in result.Problems.Where(p => p.Problem is AuditProblems.Missing or AuditProblems.Blank && (culture is null || p.Culture == culture)))
            sb.Append(Cell(p.SourceKey + ":" + p.Item)).Append(',').Append(Cell(p.DefaultText ?? "")).Append(',').Append(Cell(p.Culture)).Append("\r\n");
        return sb.ToString();
    }

    private static string Cell(string value)
    {
        // A cell that starts with = + - @ would run as a formula in a spreadsheet: prefix it.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
