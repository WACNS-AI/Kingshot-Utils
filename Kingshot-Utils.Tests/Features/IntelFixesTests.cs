using System.Globalization;
using System.Resources;
using System.Xml.Linq;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Regression tests for the intel area: the kingdoms list filter, its stored-list cache, the alliance board leader and the verdict text.</summary>
public class IntelFixesTests
{
    // --- ParseCompact never throws ---

    [Theory]
    [InlineData("100000000000000000000t")]
    [InlineData("99999999999999999b")]
    [InlineData("1e20t")]
    [InlineData("79228162514264337593543950335t")]
    public void A_compact_number_too_big_for_a_long_reads_as_not_set(string text)
    {
        Assert.Null(KingdomListFilter.ParseCompact(text));
    }

    [Fact]
    public void A_huge_range_in_the_query_string_does_not_fail_the_parse()
    {
        var f = KingdomListFilter.Parse(null, null, null, "100000000000000000000t", "99999999999999999b", "1e20t", null, null, null, null);

        Assert.False(f.HasRangeFilters);
    }

    [Fact]
    public void The_largest_long_still_reads()
    {
        Assert.Equal(9_000_000_000_000_000_000L, KingdomListFilter.ParseCompact("9000000t"));
    }

    // --- Arabic-Indic digits ---

    [Fact]
    public void Arabic_indic_digits_search_a_kingdom_number()
    {
        var f = KingdomListFilter.Parse("\u0661\u0662\u0663", null, null, null, null, null, null, null, null, null);
        var rows = new[] { Row(123), Row(1230), Row(456) };

        Assert.Equal([123, 1230], f.Apply(rows).Select(r => r.Kid).Order());
    }

    [Fact]
    public void Persian_digits_and_a_range_typed_in_arabic_digits_read()
    {
        Assert.Equal(1_500_000_000L, KingdomListFilter.ParseCompact("\u0661.\u0665B"));
        Assert.Equal(40d, KingdomListFilter.ParsePercent("\u06F4\u06F0"));
        Assert.Equal("123", KingdomListFilter.AsciiDigits("\u06F1\u06F2\u0663"));
    }

    private static KingdomStoredRow Row(int kid) => new(kid, null, new DateTime(2026, 12, 9), 1, 1, 1, 1, 1, null, null, null, null);

    // --- The stored list is read once for many visitors ---

    private sealed class StoreDown : System.Data.Common.DbException
    {
        public StoreDown()
            : base("the store went away") { }
    }

    private sealed class GatedDb : IMySqlDb
    {
        public int Queries;
        public bool Fail;
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Queries);
            await Release.Task;
            if (Fail)
                throw new StoreDown();
            return [];
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Visitors_arriving_while_the_list_loads_share_one_read()
    {
        var db = new GatedDb();
        var cache = new MemoryCache(new MemoryCacheOptions());
        // One store per visitor, as the scoped registration gives them.
        var visitors = Enumerable.Range(0, 6).Select(_ => new KingdomListStore(db, cache, TimeProvider.System).GetAsync(CancellationToken.None)).ToArray();
        db.Release.SetResult();

        await Task.WhenAll(visitors);

        // The first query finds no kingdoms, so the load ends there: once, not six times.
        Assert.Equal(1, db.Queries);
    }

    [Fact]
    public async Task A_store_outage_is_one_failed_read_not_one_per_visitor()
    {
        var db = new GatedDb { Fail = true };
        var cache = new MemoryCache(new MemoryCacheOptions());
        var visitors = Enumerable.Range(0, 6).Select(_ => new KingdomListStore(db, cache, TimeProvider.System).GetAsync(CancellationToken.None)).ToArray();
        db.Release.SetResult();

        var results = await Task.WhenAll(visitors);

        Assert.All(results, Assert.Null);
        Assert.Equal(1, db.Queries);
    }

    // --- An opted-out alliance leader is not named on the board ---

    private sealed class Privacy(params string[] removed) : IPlayerPrivacy
    {
        public ValueTask<bool> IsOptedOutAsync(PlayerRef who, CancellationToken ct = default) => new(false);

        public ValueTask<IReadOnlySet<string>> OptedOutGovernorIdsAsync(CancellationToken ct = default) => new((IReadOnlySet<string>)removed.ToHashSet());

        public ValueTask<IReadOnlyList<T>> FilterAsync<T>(IEnumerable<T> rows, Func<T, PlayerRef> who, PrivacySurface surface, CancellationToken ct = default) =>
            new((IReadOnlyList<T>)rows.ToList());

        public ValueTask<bool> MaskedAsync(PlayerRef who, PrivacySurface surface, CancellationToken ct = default) => new(false);

        public ValueTask<string> ModeAsync(PrivacySurface surface, CancellationToken ct = default) => new(PrivacyModes.Mask);
    }

    /// <summary>Answers the nickname lookup of the removed governors with the given names.</summary>
    private sealed class NamesDb(params string[] names) : IMySqlDb
    {
        public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
        {
            await Task.Yield();
            return names
                .Select(n =>
                {
                    var row = Activator.CreateInstance<T>();
                    typeof(T).GetProperty("Name")!.SetValue(row, n);
                    return row;
                })
                .ToList();
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task An_alliance_board_hides_the_name_of_an_opted_out_leader()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_alliance_power.json"));
        var service = new KingdomService(
            fake,
            Options.Create(new MightPulseOptions()),
            privacy: new Privacy("183828662"),
            history: new HistoryStore(new NamesDb(" mae "))
        );

        var board = (await service.GetBoardAsync(1241, "alliance_power", default)).Model!;

        var first = board.Rows[0];
        Assert.True(first.LeaderRemoved);
        Assert.Null(first.LeaderName);
        Assert.All(board.Rows.Skip(1), r => Assert.False(r.LeaderRemoved));
        Assert.NotNull(board.Rows[1].LeaderName);
    }

    [Fact]
    public async Task With_nobody_opted_out_the_leader_names_show()
    {
        var fake = new FakeMightPulseClient();
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_alliance_power.json"));
        var service = new KingdomService(fake, Options.Create(new MightPulseOptions()), privacy: new Privacy(), history: new HistoryStore(new NamesDb()));

        var board = (await service.GetBoardAsync(1241, "alliance_power", default)).Model!;

        Assert.Equal("Mae", board.Rows[0].LeaderName);
        Assert.All(board.Rows, r => Assert.False(r.LeaderRemoved));
    }

    // --- Visitor text never names the data provider ---

    /// <summary>Admin, advisor (signed-in) and owner-queue text may name the source; everything else is visitor-facing.</summary>
    private static readonly string[] SignedInOnly = ["Admin.", "Advisor.", "Settings.", "Queue.", "Page.admin-"];

    [Fact]
    public void No_visitor_facing_text_names_the_data_provider()
    {
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.ar.resx" })
        {
            var path = FindResx(file);
            var offenders = XDocument
                .Load(path)
                .Descendants("data")
                .Select(d => (Key: (string)d.Attribute("name")!, Value: (string?)d.Element("value") ?? string.Empty))
                .Where(d => d.Value.Contains("MightPulse", StringComparison.OrdinalIgnoreCase) && !SignedInOnly.Any(p => d.Key.StartsWith(p, StringComparison.Ordinal)))
                .Select(d => d.Key)
                .ToList();

            Assert.True(offenders.Count == 0, $"{file} names the provider in: {string.Join(", ", offenders)}");
        }
    }

    private static string FindResx(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Kingshot-Utils", "Resources", file);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException(file);
    }
}
