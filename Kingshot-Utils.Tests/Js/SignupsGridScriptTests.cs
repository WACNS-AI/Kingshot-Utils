using System.Diagnostics;
using System.Text.Json;

namespace Kingshot_Utils.Tests.Js;

/// <summary>
/// The sign-up grid script draws the same cells as <c>AvailabilityGrid</c> on the server: 24 cells from the browser's local midnight of the
/// event's date, one hour apart, each setting the UTC hour that contains its start. Run in Node under three zones.
/// </summary>
public class SignupsGridScriptTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static JsonElement Run(string zone, string startIso, int group)
    {
        var psi = new ProcessStartInfo(NodeRuntime.Require()) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.Environment["TZ"] = zone;
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils.Tests", "Js", "signups-harness.js"));
        psi.ArgumentList.Add(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "js"));
        psi.ArgumentList.Add(startIso);
        psi.ArgumentList.Add(group.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.True(p.ExitCode == 0, output + error);
        return JsonDocument.Parse(output).RootElement;
    }

    [NodeFact]
    public void In_utc_the_cells_are_the_event_date_hour_by_hour()
    {
        var r = Run("UTC", "2026-11-17T13:00:00Z", 4);
        Assert.Equal("2026-11-17T00:00:00Z", r.GetProperty("first").GetProperty("iso").GetString());
        Assert.Equal(23, r.GetProperty("last").GetProperty("utcHour").GetInt32());
        Assert.Equal(24, r.GetProperty("distinct").GetInt32());
        Assert.Equal(["00-04", "04-08", "08-12", "12-16", "16-20", "20-00"], r.GetProperty("labels").EnumerateArray().Select(e => e.GetString()));
    }

    [NodeFact]
    public void A_zone_ahead_of_utc_starts_at_its_own_midnight()
    {
        var r = Run("Europe/Istanbul", "2026-11-17T21:00:00Z", 4);
        Assert.Equal("2026-11-17T21:00:00Z", r.GetProperty("first").GetProperty("iso").GetString());
        Assert.Equal(("00", 21), (r.GetProperty("first").GetProperty("local").GetString(), r.GetProperty("first").GetProperty("utcHour").GetInt32()));
        Assert.Equal(24, r.GetProperty("distinct").GetInt32());
    }

    [NodeFact]
    public void A_half_hour_zone_sets_the_utc_hour_containing_the_cell_start()
    {
        var r = Run("Asia/Kolkata", "2026-11-17T20:00:00Z", 4);
        Assert.Equal("2026-11-17T18:30:00Z", r.GetProperty("first").GetProperty("iso").GetString());
        Assert.Equal(18, r.GetProperty("first").GetProperty("utcHour").GetInt32());
        Assert.Equal(24, r.GetProperty("distinct").GetInt32());
    }
}
