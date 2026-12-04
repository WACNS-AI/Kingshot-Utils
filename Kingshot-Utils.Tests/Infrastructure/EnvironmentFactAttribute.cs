namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>A fact that runs only when the named environment variable is set; otherwise it is reported as skipped.</summary>
public sealed class EnvironmentFactAttribute : FactAttribute
{
    public EnvironmentFactAttribute(string variable)
    {
        if (Environment.GetEnvironmentVariable(variable) is null)
            Skip = $"Set {variable} to a file path to write new speed ceilings.";
    }
}
