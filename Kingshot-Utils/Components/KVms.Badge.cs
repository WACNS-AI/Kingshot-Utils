namespace Kingshot_Utils.Components;

/// <summary>
/// A numbered shield badge (the crest's pointed shield: KvK day numbers, top ranks). <see cref="Text"/> is the number in Latin digits in
/// every language; <see cref="State"/> is <c>won</c>, <c>lost</c>, <c>tied</c>, <c>live</c> or <c>soon</c> (anything else draws no state mark)
/// and is drawn as an icon in the corner; <see cref="Label"/> is the whole accessible name ("Day 2, Research, won"); <see cref="Board"/>
/// is the larger 36 px size for a scoreboard, the default 28 px is for rows.
/// </summary>
public sealed record KShieldBadgeVm(string Text, string State, string Label, bool Board = false);
