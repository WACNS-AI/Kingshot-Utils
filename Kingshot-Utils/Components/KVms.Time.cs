namespace Kingshot_Utils.Components;

/// <summary>
/// A countdown to <see cref="TargetUtc"/>: tiles for days, hours and minutes (and seconds when <see cref="ShowSeconds"/>). The server
/// writes the value it has now as text, so the tiles read without a script; <c>js/k/countdown.js</c> keeps them current.
/// <see cref="Label"/> says what is being counted to ("Ends in") and opens the polite screen reader line.
/// At zero a one-shot countdown reloads the page once (after a short random delay so a crowd does not arrive together) unless
/// <see cref="ReloadAtZero"/> is false, which leaves it at 00. A repeating one (a daily reset) sets <see cref="RepeatSeconds"/>, the
/// length of its period from the caller's own settings or calendar data: at zero the target moves forward by whole periods and it
/// keeps counting, never reloading.
/// <see cref="Announce"/> false keeps the screen reader line as plain text (no live region): for a countdown on every page, such as
/// the header strip's reset, whose minute-by-minute update would otherwise be spoken on every page a visitor opens.
/// </summary>
public sealed record KCountdownVm(
    DateTime TargetUtc,
    bool ShowSeconds,
    string Label,
    int? RepeatSeconds = null,
    bool ReloadAtZero = true,
    bool ShowDays = true,
    bool Announce = true
);

/// <summary>One step of a <see cref="KPhaseBarVm"/>. <see cref="State"/> is <c>done</c>, <c>now</c> or <c>next</c> (anything else is read as <c>next</c>).</summary>
public sealed record KPhaseStep(string Label, string State);

/// <summary>The phases of an event, in order, with the current one marked: for example prep, battle, rewards.</summary>
public sealed record KPhaseBarVm(IReadOnlyList<KPhaseStep> Steps);
