using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Tests.Localization;

public class DataAgeTextTests
{
    /// <summary>Echoes the key and arguments, so a test sees which resource and number were picked.</summary>
    private sealed class EchoLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] =>
            new(name, name + ":" + string.Join(",", arguments.Select(a => Convert.ToString(a, CultureInfo.InvariantCulture))));

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    [Theory]
    [InlineData(0, "Data.JustNow")]
    [InlineData(1, "Data.UpdatedMinutes.One:1")]
    [InlineData(119, "Data.UpdatedMinutes.Other:119")]
    [InlineData(120, "Data.UpdatedHours.Other:2")]
    [InlineData(2879, "Data.UpdatedHours.Other:47")]
    [InlineData(2880, "Data.UpdatedDays.Other:2")]
    public void Updated_picks_the_unit_by_age(int minutes, string expected)
    {
        using var _ = new CultureScope("en");
        Assert.Equal(expected, DataAgeText.Updated(new EchoLocalizer(), minutes));
    }

    [Theory]
    [InlineData(0, "Data.SavedAgeMinutes.One:1")]
    [InlineData(5, "Data.SavedAgeMinutes.Other:5")]
    [InlineData(180, "Data.SavedAgeHours.Other:3")]
    [InlineData(4320, "Data.SavedAgeDays.Other:3")]
    public void Saved_is_never_just_now(int minutes, string expected)
    {
        using var _ = new CultureScope("en");
        Assert.Equal(expected, DataAgeText.Saved(new EchoLocalizer(), minutes));
    }

    /// <summary>
    /// SDK 10.0.116's Razor parser reads a code line starting with "&lt; 1 =&gt;" as an HTML tag and the view stops building.
    /// Relational switch arms in a view stay on one line, or move to C# (see <see cref="DataAgeText"/>).
    /// </summary>
    [Fact]
    public void No_view_starts_a_line_with_a_less_than_switch_arm()
    {
        var arm = new Regex(@"^\s*<\s*[-\w.]+\s*=>", RegexOptions.Multiline);
        var offenders = RepoPaths
            .ViewFiles()
            .Where(f => arm.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoPaths.RepoRoot(), f))
            .ToList();
        Assert.Empty(offenders);
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _ui = CultureInfo.CurrentUICulture;

        public CultureScope(string name) => CultureInfo.CurrentUICulture = new CultureInfo(name);

        public void Dispose() => CultureInfo.CurrentUICulture = _ui;
    }
}
