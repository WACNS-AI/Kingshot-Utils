// Load script for the site. It sends GET requests to the public pages listed in a
// paths file for a fixed time, then reports how many answered, how many failed,
// how fast, and how long the slow end takes.
//
// Run it with:  dotnet run scripts/load/load.cs -- --base <url> [options]
// Only point it at a test address. Pointing it at the live site sends real traffic.
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

return await Load.MainAsync(args);

static class Load
{
    const string Usage = """
        Usage: dotnet run scripts/load/load.cs -- --base <url> [options]
          --base <url>           Site to test, for example http://localhost:5199 (required)
          --paths <file>         Page list, one path per line (default scripts/load/paths.txt)
          --concurrency <n>      Requests in flight at once, 1-500 (default 10)
          --seconds <n>          How long to keep sending, 1-3600 (default 30)
          --cookie <name=value>  Sign-in cookie for pages behind sign-in (never printed)
          --allow-live           Needed to run against kingshot.wacns.com
          --self-test            Check the percentile maths and exit
        """;

    public static async Task<int> MainAsync(string[] args)
    {
        if (args.Contains("--self-test"))
        {
            return SelfTest();
        }

        Options options;
        List<PageStats> pages;
        try
        {
            options = Options.Parse(args);
            pages = ReadPaths(options.PathsFile).Select(p => new PageStats(p, new Uri(options.Base.ToString().TrimEnd('/') + p))).ToList();
        }
        catch (Exception ex) when (ex is UsageException or UriFormatException)
        {
            Console.Error.WriteLine(ex is UsageException ? ex.Message : "--base must be an http or https address.");
            Console.Error.WriteLine(Usage);
            return 2;
        }

        if (options.IsLive)
        {
            Console.WriteLine($"WARNING: this run sends real traffic to the live site ({Options.LiveHost}).");
        }

        var seconds = await RunAsync(options, pages);
        var rows = pages.Select(p => Summarize(p.Path, p.Snapshot(), seconds)).ToList();
        var total = Summarize("All pages", pages.SelectMany(p => p.Snapshot()).ToList(), seconds);
        PrintReport(options, rows, total, seconds);
        return 0;
    }

    public static double Percentile(IReadOnlyList<double> values, double percent)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        double[] sorted = values.OrderBy(v => v).ToArray();
        // Nearest-rank: the value at position ceil(percent/100 * n), counting from 1.
        int rank = (int)Math.Ceiling(percent / 100.0 * sorted.Length);
        int index = Math.Clamp(rank - 1, 0, sorted.Length - 1);
        return sorted[index];
    }

    static int SelfTest()
    {
        double[] hundred = Enumerable.Range(1, 100).Select(i => (double)i).ToArray();

        // Six answers 200, one 404, one 503, two refused with 429. Two seconds long.
        var mixed = new List<Sample>
        {
            new Sample(200, 1),
            new Sample(200, 2),
            new Sample(200, 3),
            new Sample(200, 4),
            new Sample(200, 5),
            new Sample(200, 6),
            new Sample(404, 7),
            new Sample(503, 8),
            new Sample(429, 1000),
            new Sample(429, 1000),
        };
        var summary = Summarize("mixed", mixed, 2);
        var checks = new (string Name, double Expected, double Actual)[]
        {
            ("p50 of 1..100", 50, Percentile(hundred, 50)),
            ("p95 of 1..100", 95, Percentile(hundred, 95)),
            ("p100 of 1..100", 100, Percentile(hundred, 100)),
            ("p50 of a single value", 7, Percentile(new double[] { 7 }, 50)),
            ("requests include refusals", 10, summary.Requests),
            ("refused (429) counted", 2, summary.Refused),
            ("200s counted", 6, summary.Ok),
            ("4xx excludes 429", 1, summary.ClientErrors),
            ("5xx counted", 1, summary.ServerErrors),
            ("errors = 5xx + no answer", 1, summary.Errors),
            ("req/s counts served answers only (8 in 2 s)", 4, summary.PerSecond),
            ("p50 of served answers (1..8)", 4, summary.P50),
            ("p95 of served answers (1..8)", 8, summary.P95),
            ("max excludes the 429s (1000 ms)", 8, summary.Max),
            ("warns when 2 of 100 refused", 1, MostlyRefused(2, 100) ? 1 : 0),
            ("no warning at exactly 1 of 100", 0, MostlyRefused(1, 100) ? 1 : 0),
            ("no warning with no answers", 0, MostlyRefused(0, 0) ? 1 : 0),
        };

        int failed = 0;
        foreach (var (name, expected, actual) in checks)
        {
            bool ok = actual == expected;
            if (!ok)
            {
                failed++;
            }

            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: expected {F(expected)}, got {F(actual)}");
        }

        var liveCases = new (string Url, bool Live)[]
        {
            ("https://kingshot.wacns.com", true),
            ("http://KINGSHOT.wacns.com:8080/x", true),
            ("https://www.kingshot.wacns.com/", true),
            ("http://kingshot.wacns.com./", true),
            ("https://kingshot。wacns。com/", true),
            ("http://localhost:5199", false),
            ("http://127.0.0.1:5199/", false),
            ("https://kingshot.wacns.com.example.org/", false),
            ("https://notkingshot.wacns.com/", false),
        };
        foreach (var (url, live) in liveCases)
        {
            bool got = IsLiveHost(new Uri(url));
            bool ok = got == live;
            if (!ok)
            {
                failed++;
            }

            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} live check {url}: expected {live}, got {got}");
        }

        Console.WriteLine(failed == 0 ? "Self-test passed." : $"Self-test failed: {failed} check(s).");
        return failed == 0 ? 0 : 1;
    }

    // True when the address points at the live site or any subdomain of it, on any
    // scheme, port or path. Compares the ASCII form of the host, so a trailing dot
    // ("kingshot.wacns.com.") or full-width dots are not a way around the check.
    public static bool IsLiveHost(Uri baseUri)
    {
        string host = baseUri.IdnHost.TrimEnd('.').ToLowerInvariant();
        return host == Options.LiveHost || host.EndsWith("." + Options.LiveHost, StringComparison.Ordinal);
    }

    static List<string> ReadPaths(string file)
    {
        if (!File.Exists(file))
        {
            throw new UsageException($"Paths file not found: {file}");
        }

        var paths = new List<string>();
        foreach (string raw in File.ReadAllLines(file))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (!line.StartsWith('/'))
            {
                throw new UsageException($"Each path must start with /: {line}");
            }

            paths.Add(line);
        }

        if (paths.Count == 0)
        {
            throw new UsageException($"No paths in {file}.");
        }

        return paths;
    }

    static async Task<double> RunAsync(Options o, List<PageStats> pages)
    {
        using var client = new HttpClient(
            new SocketsHttpHandler
            {
                // A redirect is an answer, not something to follow: a 302 to sign-in is counted as a 302.
                AllowAutoRedirect = false,
                MaxConnectionsPerServer = o.Concurrency,
            }
        )
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(o.Seconds));
        var clock = Stopwatch.StartNew();
        int ticket = -1;
        var workers = new Task[o.Concurrency];
        for (int w = 0; w < workers.Length; w++)
        {
            workers[w] = Task.Run(async () =>
            {
                while (!deadline.IsCancellationRequested)
                {
                    // Take pages in turn so each page gets about the same number of requests.
                    int index = (int)((uint)Interlocked.Increment(ref ticket) % (uint)pages.Count);
                    await SendOneAsync(client, pages[index], o.Cookie);
                }
            });
        }

        await Task.WhenAll(workers);
        clock.Stop();
        return clock.Elapsed.TotalSeconds;
    }

    // The time limit only stops new requests from starting. A request already sent is
    // waited for (the client timeout bounds it) and counted, so a page that hangs is
    // not hidden by the cut-off.
    static async Task SendOneAsync(HttpClient client, PageStats page, string? cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, page.Url);
        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        long started = Stopwatch.GetTimestamp();
        int? status = null;
        try
        {
            using HttpResponseMessage response = await client.SendAsync(request);
            status = (int)response.StatusCode;
            // Read the whole body too, so the time matches what a visitor waits for.
            await response.Content.ReadAsByteArrayAsync();
        }
        catch (Exception)
        {
            // No answer (timeout, refused connection, DNS failure): counted as an error.
        }

        page.Record(new Sample(status, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
    }

    // Pure: the same samples always give the same summary. Refused (429) answers are
    // counted on their own and left out of the speed figures.
    static Summary Summarize(string label, IReadOnlyList<Sample> samples, double seconds)
    {
        var served = samples.Where(s => s.Status != 429).ToList();
        var ms = served.Select(s => s.Milliseconds).ToList();
        return new Summary(
            label,
            samples.Count,
            served.Count(s => s.Status / 100 == 2),
            served.Count(s => s.Status / 100 == 3),
            served.Count(s => s.Status / 100 == 4),
            served.Count(s => s.Status / 100 == 5),
            served.Count(s => s.Status is null),
            samples.Count(s => s.Status == 429),
            served.Count / seconds,
            Percentile(ms, 50),
            Percentile(ms, 95),
            ms.Count == 0 ? double.NaN : ms.Max()
        );
    }

    // True when more than 1% of the answers were refused by the site's rate limit.
    static bool MostlyRefused(int refused, int requests) => requests > 0 && refused * 100 > requests;

    static void PrintReport(Options o, IReadOnlyList<Summary> rows, Summary total, double seconds)
    {
        Console.WriteLine($"Base {o.Base.ToString().TrimEnd('/')}, {o.Concurrency} in flight, ran {F(seconds)} s.");
        Console.WriteLine();
        foreach (var row in rows.Append(total))
        {
            Console.WriteLine(
                $"{row.Label}: {row.Requests} requests, {row.Errors} errors "
                    + $"({row.ServerErrors} 5xx, {row.NoAnswer} no answer), {row.Refused} refused (429), "
                    + $"{F(row.PerSecond)} req/s, p50 {F(row.P50)} ms, p95 {F(row.P95)} ms, max {F(row.Max)} ms. "
                    + $"Status: 2xx {row.Ok}, 3xx {row.Redirects}, 4xx {row.ClientErrors}."
            );
        }

        Console.WriteLine();
        Console.WriteLine(
            "| Page | Requests | Errors | Refused (429) | Req/s | p50 ms | p95 ms | Max ms | 2xx | 3xx | 4xx | 5xx | No answer |"
        );
        Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var row in rows.Append(total))
        {
            Console.WriteLine(
                $"| {row.Label} | {row.Requests} | {row.Errors} | {row.Refused} | {F(row.PerSecond)} | {F(row.P50)} | "
                    + $"{F(row.P95)} | {F(row.Max)} | {row.Ok} | {row.Redirects} | {row.ClientErrors} | "
                    + $"{row.ServerErrors} | {row.NoAnswer} |"
            );
        }

        if (MostlyRefused(total.Refused, total.Requests))
        {
            Console.WriteLine();
            Console.WriteLine(
                $"WARNING: {total.Refused} of {total.Requests} answers ({F(100.0 * total.Refused / total.Requests)}%) "
                    + "were 429 Too Many Requests. These numbers measure the site's rate limit, not page speed."
            );
            Console.WriteLine(
                "On the TEST site only, raise the two rate limits in Admin > Settings for the run, then put them back "
                    + "(see docs/ops/load-baseline.md), and run again."
            );
        }
    }

    static string F(double value) => double.IsNaN(value) ? "-" : value.ToString("0.0", CultureInfo.InvariantCulture);

    sealed record Sample(int? Status, double Milliseconds);

    sealed record Summary(
        string Label,
        int Requests,
        int Ok,
        int Redirects,
        int ClientErrors,
        int ServerErrors,
        int NoAnswer,
        int Refused,
        double PerSecond,
        double P50,
        double P95,
        double Max
    )
    {
        public int Errors => ServerErrors + NoAnswer;
    }

    sealed class PageStats
    {
        readonly object gate = new();
        readonly List<Sample> samples = new();

        public PageStats(string path, Uri url)
        {
            Path = path;
            Url = url;
        }

        public string Path { get; }

        public Uri Url { get; }

        public void Record(Sample sample)
        {
            lock (gate)
            {
                samples.Add(sample);
            }
        }

        public List<Sample> Snapshot()
        {
            lock (gate)
            {
                return samples.ToList();
            }
        }
    }

    sealed class UsageException : Exception
    {
        public UsageException(string message)
            : base(message) { }
    }

    sealed record Options(Uri Base, string PathsFile, int Concurrency, int Seconds, string? Cookie, bool AllowLive)
    {
        public const string LiveHost = "kingshot.wacns.com";

        public bool IsLive => IsLiveHost(Base);

        public static Options Parse(string[] args)
        {
            string? baseText = null;
            string? cookie = null;
            string pathsFile = "scripts/load/paths.txt";
            int concurrency = 10;
            int seconds = 30;
            bool allowLive = false;

            for (int i = 0; i < args.Length; i++)
            {
                string name = args[i];
                switch (name)
                {
                    case "--base":
                        baseText = NextValue(args, ref i);
                        break;
                    case "--paths":
                        pathsFile = NextValue(args, ref i);
                        break;
                    case "--cookie":
                        cookie = NextValue(args, ref i);
                        break;
                    case "--concurrency":
                        concurrency = NextInt(args, ref i, 1, 500);
                        break;
                    case "--seconds":
                        seconds = NextInt(args, ref i, 1, 3600);
                        break;
                    case "--allow-live":
                        allowLive = true;
                        break;
                    case "--self-test":
                        break;
                    default:
                        // Echo only the option name: a stray value could be a cookie.
                        string shown = name.StartsWith("--", StringComparison.Ordinal) ? name.Split('=')[0] : "argument";
                        throw new UsageException($"Unknown {shown}.");
                }
            }

            if (baseText is null)
            {
                throw new UsageException("--base is required.");
            }

            Uri? baseUri = Uri.TryCreate(baseText, UriKind.Absolute, out var parsed) ? parsed : null;
            if (baseUri is null || (baseUri.Scheme != "http" && baseUri.Scheme != "https"))
            {
                throw new UsageException("--base must be an http or https address.");
            }

            if (cookie is not null && (!cookie.Contains('=') || cookie.StartsWith('=') || cookie.Any(c => char.IsControl(c))))
            {
                throw new UsageException("--cookie must look like name=value.");
            }

            var options = new Options(baseUri, pathsFile, concurrency, seconds, cookie, allowLive);
            if (options.IsLive && !allowLive)
            {
                throw new UsageException(
                    $"Refusing to run against {LiveHost}. Add --allow-live only if you mean to send traffic to the live site."
                );
            }

            return options;
        }

        static string NextValue(string[] args, ref int i)
        {
            string name = args[i];
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"{name} needs a value.");
            }

            return args[++i];
        }

        static int NextInt(string[] args, ref int i, int min, int max)
        {
            string name = args[i];
            string value = NextValue(args, ref i);
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < min || number > max)
            {
                throw new UsageException($"{name} must be a whole number from {min} to {max}.");
            }

            return number;
        }
    }
}
