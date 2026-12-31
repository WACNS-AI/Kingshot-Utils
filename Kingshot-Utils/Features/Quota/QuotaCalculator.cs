using System.Reflection;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>
/// The planner's arithmetic (§6.3), with no I/O: consumers' lines times the cost factor of their kind, less the free-website discount, added up
/// per scenario into the visitors, background, own-budget and other lanes, then compared with the key capacity. It never saves or disables
/// anything (owner rule: sources are never paused on their own).
/// </summary>
public static class QuotaCalculator
{
    public const int SiteSampleMin = 50;
    public const string LaneInfo = "info";
    public const string LaneOwn = "own";
    public const string LaneBackground = "background";
    public const string LaneOther = "other";

    /// <summary>Whether the consumer's switch is on in the given settings. No switch, or one that is not a boolean, counts as on.</summary>
    public static bool IsEnabled(IQuotaConsumer consumer, SiteSettings site, ISettingsView settings)
    {
        var key = consumer.EnabledSettingKey;
        if (string.IsNullOrEmpty(key))
            return true;
        if (key.StartsWith("site.", StringComparison.Ordinal))
        {
            var prop = typeof(SiteSettings).GetProperty(key["site.".Length..], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            return prop?.PropertyType == typeof(bool) ? (bool)prop.GetValue(site)! : true;
        }

        try
        {
            return settings.Get(new SettingKey<bool>(key));
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidCastException)
        {
            return true;
        }
    }

    public static string LaneOf(IQuotaConsumer c) =>
        c.Informational ? LaneInfo
        : c.OwnBudget ? LaneOwn
        : c.SourceTags.Count > 0 && c.SourceTags.All(t => ApiCallSource.Background.Contains(t)) ? LaneBackground
        : LaneOther;

    public static QuotaPlan Build(
        IReadOnlyList<IQuotaConsumer> consumers,
        SiteSettings site,
        ISettingsView settings,
        QuotaFacts facts,
        IReadOnlyDictionary<string, bool>? whatIf = null
    )
    {
        // A warn level above the headroom level is read as the headroom level: "Tight" is never skipped.
        var headroom = Math.Clamp(settings.Get(QuotaSettings.HeadroomPercent), 1, 100);
        var warn = Math.Min(headroom, Math.Clamp(settings.Get(QuotaSettings.WarnPercent), 1, 100));
        var failed = new List<QuotaFinding>();

        var rows = new List<(IQuotaConsumer C, bool Now, bool On, List<QuotaLineCost> Normal, List<QuotaLineCost> Prep)>();
        foreach (var c in consumers.OrderBy(c => c.FeatureKey, StringComparer.Ordinal))
        {
            var now = IsEnabled(c, site, settings);
            var on = whatIf is not null && whatIf.TryGetValue(c.FeatureKey, out var w) ? w : now;
            rows.Add((c, now, on, Costed(c, QuotaScenario.NormalDay, site, settings, facts, failed), Costed(c, QuotaScenario.KvkPrepDay, site, settings, facts, failed)));
        }

        var normal = Totals(rows.Select(r => (r.C, r.On, r.Normal)).ToList(), QuotaScenario.NormalDay, site, settings, facts, warn, headroom, failed);
        var prep = Totals(rows.Select(r => (r.C, r.On, r.Prep)).ToList(), QuotaScenario.KvkPrepDay, site, settings, facts, warn, headroom, failed);

        var plans = rows
            .Select(r =>
            {
                var kinds = r.Normal.Select(l => l.Line.CostKind).Distinct().ToList();
                double? observed = facts.BySourceKind.Count == 0 ? null : facts.AvgPerDay(r.C.SourceTags.ToList(), kinds);
                return new QuotaConsumerPlan(
                    r.C,
                    r.On,
                    r.Now,
                    new QuotaScenarioLines(QuotaScenario.NormalDay, r.Normal, r.Normal.Sum(l => l.Charged)),
                    new QuotaScenarioLines(QuotaScenario.KvkPrepDay, r.Prep, r.Prep.Sum(l => l.Charged)),
                    observed,
                    LaneOf(r.C)
                );
            })
            .ToList();

        return new QuotaPlan(facts, plans, normal, prep, warn, headroom, site.MightPulseApiEnabled, whatIf is { Count: > 0 }, DataSourceCostOf(settings, facts));
    }

    /// <summary>The data source's monthly cost spread over the days of the month, and over the calls of one day's capacity. No I/O.</summary>
    public static DataSourceCost DataSourceCostOf(ISettingsView settings, QuotaFacts facts)
    {
        var monthly = Math.Max(0m, settings.Get(QuotaSettings.DataSourceCostAmount));
        var days = Math.Clamp(settings.Get(QuotaSettings.CostDaysPerMonth), 1, 31);
        var currency = (settings.Get(QuotaSettings.DataSourceCostCurrency) ?? string.Empty).Trim().ToUpperInvariant();
        var perDay = monthly / days;
        decimal? perCall = facts.DailyCapacity > 0 ? perDay / facts.DailyCapacity : null;
        return new DataSourceCost(monthly, currency, days, perDay, perCall, facts.DailyCapacity);
    }

    private static List<QuotaLineCost> Costed(
        IQuotaConsumer c,
        QuotaScenario scenario,
        SiteSettings site,
        ISettingsView settings,
        QuotaFacts facts,
        List<QuotaFinding> failed
    )
    {
        IReadOnlyList<QuotaLine> lines;
        try
        {
            lines = c.Estimate(new QuotaContext(site, settings, facts, scenario));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!failed.Any(f => f.FeatureKey == c.FeatureKey))
                failed.Add(new QuotaFinding("Admin.Quota.Finding.EstimateFailed", [], QuotaVerdict.Tight, c.FeatureKey));
            lines = [];
        }

        return lines.Select(l => CostLine(l, site, settings, facts)).ToList();
    }

    public static QuotaLineCost CostLine(QuotaLine line, SiteSettings site, ISettingsView settings, QuotaFacts facts)
    {
        var (factor, source, mode) = CostFactor(line.CostKind, line.UnitsPerCall, settings, facts);
        // An estimate built from observed API-only calls already leaves out what the website answered: no second discount.
        var hit = line.ApiOnly ? 0 : SiteHit(line.CostKind, site, settings, facts);
        var requests = line.Cost == CostClass.Charged ? Math.Max(0, line.CallsPerDay) * (1 - hit) : 0;
        return new QuotaLineCost(line, factor, source, mode, hit, requests * factor, false, requests);
    }

    /// <summary>The requests one call of a kind is billed as: observed when enough calls were seen, else what its cost setting says.</summary>
    public static (double Factor, string Source, string Mode) CostFactor(string kind, double unitsPerCall, ISettingsView settings, QuotaFacts facts)
    {
        var mode = CostModeOf(settings, kind);
        if (settings.Get(QuotaSettings.UseObservedCost) && facts.Observed.TryGetValue(kind, out var o) && o.Calls >= settings.Get(QuotaSettings.ObservedMinCalls) && o.CostFactor > 0)
            return (o.CostFactor, "observed", mode);
        return (mode == CostMode.PerCall ? 1d : Math.Max(1d, unitsPerCall), "assumed", mode);
    }

    private static string CostModeOf(ISettingsView settings, string kind)
    {
        try
        {
            return settings.Get(QuotaSettings.Cost(kind));
        }
        catch (KeyNotFoundException)
        {
            return CostMode.PerCall;
        }
    }

    /// <summary>The share of a kind's requests the free website answers: measured over the last days when the sample is big enough, else the assumed percent. 0 for a kind the website does not serve.</summary>
    public static double SiteHit(string kind, SiteSettings site, ISettingsView settings, QuotaFacts facts)
    {
        if (!site.SiteSourceEnabled || !site.SiteSourceKinds.Contains(QuotaKinds.SiteName(kind), StringComparer.OrdinalIgnoreCase))
            return 0;
        if (facts.Observed.TryGetValue(kind, out var o) && o.SiteHitRatio is { } ratio && o.SiteSample >= SiteSampleMin)
            return Math.Clamp(ratio, 0, 1);
        return Math.Clamp(settings.Get(QuotaSettings.AssumeSiteHitPercent), 0, 100) / 100.0;
    }

    private static QuotaTotals Totals(
        IReadOnlyList<(IQuotaConsumer C, bool On, List<QuotaLineCost> Lines)> rows,
        QuotaScenario scenario,
        SiteSettings site,
        ISettingsView settings,
        QuotaFacts facts,
        double warn,
        double headroom,
        List<QuotaFinding> failed
    )
    {
        double Sum(string lane, bool fillingOnly = false) =>
            rows.Where(r => r.On && LaneOf(r.C) == lane).Sum(r => r.Lines.Where(l => !fillingOnly || l.Line.FillsRemaining).Sum(l => l.Charged));

        var findings = new List<QuotaFinding>(failed);
        var visitors = Math.Max(facts.VisitorCallsPerDay, Math.Max(0, settings.Get(QuotaSettings.VisitorFloor)));
        var bgPlanned = Sum(LaneBackground);
        // The cap counts requests (the budget guard counts api_calls rows): cut the request count first, then convert to quota units.
        var bgRequests = rows.Where(r => r.On && LaneOf(r.C) == LaneBackground).Sum(r => r.Lines.Sum(l => l.Requests));
        var bgCap = Math.Max(0, site.BackgroundMaxCallsPerDay);
        var capped = bgRequests > bgCap;
        var bg = capped ? bgPlanned * (bgCap / bgRequests) : bgPlanned;
        if (capped)
            findings.Add(new QuotaFinding("Admin.Quota.Finding.BackgroundCap", [bgCap.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)], QuotaVerdict.Fits));

        // A line that takes whatever room is left (the auto-scaled crawler) is clipped to the background room the other lines leave.
        var fixedOwn = Sum(LaneOwn) - Sum(LaneOwn, fillingOnly: true);
        var fill = Sum(LaneOwn, fillingOnly: true);
        if (facts.BackgroundDailyCapacity > 0 && fill > 0)
        {
            var room = Math.Max(0, facts.BackgroundDailyCapacity - bg - fixedOwn);
            if (fill > room)
            {
                var scale = room / fill;
                foreach (var r in rows.Where(r => r.On && LaneOf(r.C) == LaneOwn))
                    for (var i = 0; i < r.Lines.Count; i++)
                        if (r.Lines[i].Line.FillsRemaining)
                            r.Lines[i] = r.Lines[i] with { Charged = r.Lines[i].Charged * scale, Clipped = true };
            }
        }

        var own = Sum(LaneOwn);
        var other = Sum(LaneOther);
        var planned = visitors + bg + own + other;
        long capacity = Math.Max(0, facts.DailyCapacity);

        double? percent = capacity > 0 ? planned / capacity * 100 : null;
        var verdict = percent is { } p ? Level(p, warn, headroom) : QuotaVerdict.Unknown;

        if (capacity > 0)
        {
            // The background lane, against what the reserve leaves of each key.
            var lane = bg + own;
            if (lane > 0)
            {
                var laneLevel = facts.BackgroundDailyCapacity > 0 ? Level(lane / facts.BackgroundDailyCapacity * 100, warn, headroom) : QuotaVerdict.Over;
                if (laneLevel > QuotaVerdict.Fits)
                    findings.Add(new QuotaFinding("Admin.Quota.Finding.BackgroundLane", [Fmt(lane), Fmt(facts.BackgroundDailyCapacity)], laneLevel));
            }

            // Mighty-only lines cannot run on a free key.
            foreach (var r in rows.Where(r => r.On && r.Lines.Any(l => l.Line.MightyOnly)))
            {
                var mighty = r.Lines.Where(l => l.Line.MightyOnly).Sum(l => l.Charged);
                if (facts.MightyKeys == 0)
                    findings.Add(new QuotaFinding("Admin.Quota.Finding.NeedsMighty", [], QuotaVerdict.Over, r.C.FeatureKey));
                else
                {
                    var level = facts.MightyBackgroundDailyCapacity > 0 ? Level(mighty / facts.MightyBackgroundDailyCapacity * 100, warn, headroom) : QuotaVerdict.Over;
                    if (level > QuotaVerdict.Fits)
                        findings.Add(new QuotaFinding("Admin.Quota.Finding.MightyCapacity", [Fmt(mighty), Fmt(facts.MightyBackgroundDailyCapacity)], level, r.C.FeatureKey));
                }
            }

            // A burst against the per-minute allowance.
            if (facts.PerMinuteCapacity > 0)
            {
                var limit = facts.PerMinuteCapacity * Math.Clamp(settings.Get(QuotaSettings.BurstSharePercent), 1, 100) / 100.0;
                foreach (var r in rows.Where(r => r.On && r.Lines.Any(l => l.Line.BurstCalls > limit)))
                    findings.Add(new QuotaFinding("Admin.Quota.Finding.Burst", [Fmt(r.Lines.Max(l => l.Line.BurstCalls)), Fmt(facts.PerMinuteCapacity)], QuotaVerdict.Tight, r.C.FeatureKey));
            }

            foreach (var f in findings)
                if (f.Level > verdict)
                    verdict = f.Level;
        }

        return new QuotaTotals(scenario, visitors, bg, bgPlanned, capped, own, other, planned, capacity, percent, verdict, findings);
    }

    public static QuotaVerdict Level(double percent, double warn, double headroom) =>
        percent <= warn ? QuotaVerdict.Fits
        : percent <= headroom ? QuotaVerdict.Tight
        : QuotaVerdict.Over;

    private static string Fmt(double v) => Math.Round(v).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
