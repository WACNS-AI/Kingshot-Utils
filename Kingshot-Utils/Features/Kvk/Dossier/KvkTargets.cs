using Kingshot_Utils.Features.Sensitive;

namespace Kingshot_Utils.Features.Kvk.Dossier;

/// <summary>
/// "Who to hit" (spec S5 4.3.1): strong opponent players with no shield, from stored copies only. Pure, so each of the seven rules is tested on
/// its own. A player is a confirmed target only when a stored copy no older than the limit says there is no shield (or a burn); anything less
/// certain goes to the unconfirmed group and is never ranked as a target.
/// </summary>
public static class KvkTargets
{
    public static KvkTargetsResult Select(IReadOnlyList<DossierPlayer> board, TargetRules rules, DateTimeOffset now)
    {
        var maxAge = TimeSpan.FromMinutes(Math.Max(0, rules.MaxAgeMinutes));
        var confirmed = new List<DossierPlayer>();
        var unconfirmed = new List<DossierPlayer>();

        // 1. The pool is the first rows of the power board.
        foreach (var p in board.OrderBy(p => p.Rank).Take(Math.Max(0, rules.Pool)))
        {
            // 2. An opted-out player is dropped, never masked. 3. Below the power floor is not a target.
            if (p.Hidden || p.Power < rules.MinPower)
                continue;

            // 5. No copy, or a copy older than the limit: unconfirmed.
            if (p.Shield is not { DataAsOfUtc: { } asOf } shield || now - asOf > maxAge)
            {
                unconfirmed.Add(p);
                continue;
            }

            // 4. A fresh copy: no shield or a burn confirms; a shield excludes. 7. Burning players stay only while the setting says so.
            switch (shield.Kind)
            {
                case ShieldKind.None:
                    confirmed.Add(p);
                    break;
                case ShieldKind.Burn when rules.ShowBurning:
                    confirmed.Add(p);
                    break;
            }
        }

        // 6. Strongest first; ties by alliance tag, then name.
        static IOrderedEnumerable<DossierPlayer> Order(IEnumerable<DossierPlayer> rows) =>
            rows.OrderByDescending(p => p.Power)
                .ThenBy(p => p.Tag ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Name ?? "", StringComparer.OrdinalIgnoreCase);

        return new KvkTargetsResult(
            Order(confirmed).Take(Math.Max(0, rules.Shown)).ToList(),
            Order(unconfirmed).ToList(),
            rules.MaxAgeMinutes
        );
    }
}
