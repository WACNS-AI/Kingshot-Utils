using System.Text.Json;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Loads the recorded MightPulse responses in Fixtures/ with the app's own serializer options.</summary>
public static class TestFixtures
{
    public static T Load<T>(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", file);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), MightPulseJson.Options)!;
    }
}
