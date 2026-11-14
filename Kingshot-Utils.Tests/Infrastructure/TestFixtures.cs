using System.Text.Json;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Loads the recorded MightPulse responses in Fixtures/ with the app's own serializer options.</summary>
public static class TestFixtures
{
    /// <summary>The raw JSON of a fixture, as the API sent it.</summary>
    public static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));

    public static T Load<T>(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", file);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), MightPulseJson.Options)!;
    }
}
