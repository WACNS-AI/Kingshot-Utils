using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// Pins what Program.cs registers: for every service type the registrations in order (the last one wins when it is resolved,
/// and a TryAdd call keeps whichever came first), and the order the hosted services start in. Regrouping Program.cs into
/// Add&lt;Name&gt;() calls must leave this file unchanged; an intended change to the registrations updates it on purpose
/// (set KS_WRITE_SNAPSHOT=1 and run this test once to rewrite it).
/// </summary>
public class ServiceRegistrationOrderTests
{
    private const string SnapshotFile = "Fixtures/service-registrations.txt";
    private const string OurNamespace = "Kingshot_Utils";
    private const string SettingDefType = "Kingshot_Utils.Settings.SettingDef";

    [Fact]
    public void Registrations_and_hosted_service_order_match_the_snapshot()
    {
        using var factory = new SiteFactory();
        IServiceCollection? captured = null;
        factory.ConfigureTestServices(services => captured = services);
        using var client = factory.CreateClient(); // builds the host, which runs the registrations

        var lines = new List<string>();
        foreach (
            var group in captured!
                .GroupBy(d => Describe(d.ServiceType) + (d.IsKeyedService ? "[" + d.ServiceKey + "]" : ""))
                .OrderBy(g => g.Key, StringComparer.Ordinal)
        )
        {
            // Setting definitions are left out: every one is the same line ("Singleton ...SettingDef (instance)"), so two
            // branches that each add settings merge into one copy of the added lines and the count goes silently wrong in
            // the merge queue. The settings catalog has its own tests (keys, defaults, ranges, texts).
            if (group.Key == SettingDefType)
                continue;
            var registrations = group.Select(d => "    " + d.Lifetime + " " + Implementation(d)).ToList();
            // Only what involves our code: the framework's own registrations differ by operating system (Kestrel adds a
            // named-pipe transport and logging an event-log provider on Windows only), which would make the snapshot fail
            // on the Linux runner. A framework service type keeps only our own implementations, in their order.
            if (!group.Key.StartsWith(OurNamespace, StringComparison.Ordinal))
                registrations = registrations.Where(r => r.Contains(OurNamespace, StringComparison.Ordinal)).ToList();
            if (registrations.Count == 0)
                continue;
            lines.Add(group.Key);
            lines.AddRange(registrations);
        }

        lines.Add("HOSTED SERVICES (start order)");
        lines.AddRange(factory.Services.GetServices<IHostedService>().Select(h => "    " + Describe(h.GetType())));

        lines.Add("TRYADD RESOLVED TYPES");
        lines.Add("    TimeProvider " + Describe(factory.Services.GetRequiredService<TimeProvider>().GetType()));
        lines.Add("    SummaryCache " + Describe(factory.Services.GetRequiredService<Kingshot_Utils.Data.SummaryCache>().GetType()));

        var actual = string.Join("\n", lines) + "\n";
        var path = Path.Combine(AppContext.BaseDirectory, SnapshotFile);
        if (Environment.GetEnvironmentVariable("KS_WRITE_SNAPSHOT") == "1")
        {
            var source = Path.Combine(FindTestProject(), SnapshotFile);
            File.WriteAllText(source, actual);
            return;
        }

        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), actual);
    }

    private static string Implementation(ServiceDescriptor d) =>
        d.IsKeyedService
            ? (
                d.KeyedImplementationType is { } kt ? Describe(kt)
                : d.KeyedImplementationInstance is { } ki ? Describe(ki.GetType()) + " (instance)"
                : "factory"
            )
        : d.ImplementationType is { } t ? Describe(t)
        : d.ImplementationInstance is { } i ? Describe(i.GetType()) + " (instance)"
        : "factory";

    private static string Describe(Type type) =>
        type.IsGenericType
            ? type.Namespace + "." + type.Name + "<" + string.Join(",", type.GetGenericArguments().Select(Describe)) + ">"
            : type.FullName ?? type.Name;

    private static string FindTestProject()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.Tests", "Kingshot-Utils.Tests.csproj")))
            dir = dir.Parent;
        return dir is null
            ? throw new InvalidOperationException("Kingshot-Utils.Tests.csproj not found above the test output.")
            : Path.Combine(dir.FullName, "Kingshot-Utils.Tests");
    }
}
