namespace Kingshot_Utils.MightPulse;

/// <summary>
/// What one call takes from its account's limits: a number of requests, and for a call with every member of an alliance also the
/// rest of the current minute (<see cref="UsesUpMinute"/>). Limits belong to the Discord account, not to the key.
/// </summary>
public readonly record struct RequestCost(int Requests, bool UsesUpMinute = false)
{
    public static readonly RequestCost One = new(1);
}
