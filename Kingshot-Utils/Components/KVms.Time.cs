namespace Kingshot_Utils.Components;

/// <summary>
/// A countdown to <see cref="TargetUtc"/>: tiles for days, hours and minutes (and seconds when <see cref="ShowSeconds"/>). The server
/// writes the value it has now as text, so the tiles read without a script; <c>js/k/countdown.js</c> keeps them current.
/// <see cref="Label"/> says what is being counted to ("Ends in") and opens the polite screen reader line.
/// </summary>
public sealed record KCountdownVm(DateTime TargetUtc, bool ShowSeconds, string Label);

/// <summary>One step of a <see cref="KPhaseBarVm"/>. <see cref="State"/> is <c>done</c>, <c>now</c> or <c>next</c> (anything else is read as <c>next</c>).</summary>
public sealed record KPhaseStep(string Label, string State);

/// <summary>The phases of an event, in order, with the current one marked: for example prep, battle, rewards.</summary>
public sealed record KPhaseBarVm(IReadOnlyList<KPhaseStep> Steps);
