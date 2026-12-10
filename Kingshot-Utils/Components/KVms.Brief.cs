namespace Kingshot_Utils.Components;

/// <summary>
/// One card of Home's briefing (<c>K/_BriefCard</c>, S9 section 4.2): the whole card is a link to <see cref="Href"/>. <see cref="Tone"/> is
/// <c>battle</c>, <c>info</c>, <c>gift</c>, <c>win</c> or empty (the neutral accent); <see cref="TopLine"/> is the kind label, <see cref="Title"/> one sentence,
/// <see cref="Meta"/> one quiet line. <see cref="ActionLabel"/> is the call to action, drawn like a small button but never a control of its own;
/// <see cref="ActionFilled"/> fills it. <see cref="Icon"/> names a glyph of the partial's small set (kvk, lineup, codes, signup, event, target, verify).
/// </summary>
public sealed record KBriefCardVm(
    string Href,
    string? Tone,
    string TopLine,
    string Title,
    string? Meta,
    string ActionLabel,
    bool ActionFilled = false,
    string Icon = "event"
);
