using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Settings;

/// <summary>The outcome of a write: ok, or a resource key (with arguments for its placeholders) naming the problem.</summary>
public sealed record SettingResult(bool Ok, string? ErrorKey = null, IReadOnlyList<string>? ErrorArgs = null)
{
    public static SettingResult Success { get; } = new(true);

    public static SettingResult Fail(string errorKey, params string[] args) => new(false, errorKey, args);
}

/// <summary>A setting as the admin sees it. A <c>Sensitive</c> setting never carries its value: <see cref="Value"/> is null and <see cref="HasValue"/> says whether one is set.</summary>
public sealed record SettingState(SettingDef Def, object? Value, object Default, bool Modified, DateTime? UpdatedUtc, string? UpdatedBy)
{
    public bool HasValue => Modified;
}

/// <summary>Raised after a catalog setting changed (or was reset). <c>Old</c> and <c>New</c> are the effective values, defaults included.</summary>
public sealed record SettingChanged(string Key, object Old, object New, DateTime OccurredUtc) : IDomainEvent;

public interface ISettings
{
    Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default);

    /// <summary>The value from the in-memory snapshot. Never waits on the database: a stale snapshot starts a background reload, and until the first load the default applies.</summary>
    T Current<T>(SettingKey<T> key);

    /// <summary>Validates and saves one setting. A value equal to the default removes the override.</summary>
    Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default);

    /// <summary>Deletes the override; the default applies again. Works for retired keys too (the startup sweep uses it).</summary>
    Task ResetAsync(string key, string? by, CancellationToken ct = default);

    /// <summary>The settings of a group (or all), optionally narrowed by a text found in the key. Retired keys are left out.</summary>
    Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default);
}
