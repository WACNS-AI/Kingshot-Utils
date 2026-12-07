namespace Kingshot_Utils.Settings;

/// <summary>What one group form post produced. <see cref="Errors"/> holds every invalid field (key to error); empty means all saved.</summary>
public sealed record GroupSaveResult(IReadOnlyDictionary<string, SettingResult> Errors, int Saved)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>The generic group form: reads the posted text of every field of a group, checks all of them, and saves all or nothing.</summary>
public sealed class SettingsGroupService(AppSettings settings, IEnumerable<SettingDef> defs)
{
    /// <summary>Form field name for a setting.</summary>
    public const string FieldPrefix = "setting:";

    /// <summary>The group's editable (not retired) settings.</summary>
    public IReadOnlyList<SettingDef> Defs(string group) =>
        defs.Where(d => d.Group == group && !d.Retired).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();

    /// <param name="posted">Setting key to posted text. A key that is absent is left alone; a blank Sensitive field means "unchanged".</param>
    public async Task<GroupSaveResult> SaveAsync(string group, IReadOnlyDictionary<string, string> posted, string? by, CancellationToken ct)
    {
        var errors = new Dictionary<string, SettingResult>();
        var changes = new Dictionary<string, string>();
        foreach (var def in Defs(group))
        {
            if (!posted.TryGetValue(def.Key, out var raw) || (def.Sensitive && string.IsNullOrEmpty(raw)))
                continue;
            var (json, error) = SettingFormCodec.ToJson(def, raw);
            if (error is not null)
                errors[def.Key] = error;
            else
                changes[def.Key] = json!;
        }

        var batch = await settings.SetManyAsync(changes, by, ct, validateOnly: errors.Count > 0);
        foreach (var (key, error) in batch.Errors)
            errors[key] = error;
        return errors.Count > 0 ? new GroupSaveResult(errors, 0) : new GroupSaveResult(errors, batch.Saved);
    }
}
