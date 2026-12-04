using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Events;

/// <summary>One event on the public list.</summary>
public sealed record SignupListItem(EventInstance Event, EventType Type, long Count, bool Open);

/// <summary>One type with a "next" link (it has an upcoming event or a repeat rule).</summary>
public sealed record SignupNextLink(string Slug, string Name);

/// <summary>The published lineup page.</summary>
/// <param name="Bench">One page of the bench (the players without a place), from the database.</param>
public sealed record LineupPageVm(EventInstance Event, EventType Type, LineupVm Lineup, Paged<LineupMember> Bench, string PageUrl);

/// <param name="Events">The upcoming and open events, one page.</param>
/// <param name="Past">The past events, one page; null unless <paramref name="PastOpen"/>.</param>
public sealed record SignupsIndexVm(
    Paged<SignupListItem> Events,
    IReadOnlyList<SignupNextLink> Next,
    string? Intro,
    string? Notice,
    bool PastOpen,
    Paged<SignupListItem>? Past
);

/// <param name="Mine">The visitor's own entry (from the edit cookie or edit link), or null.</param>
/// <param name="EditToken">The visitor's token, for the "copy your edit link" button; null without an entry.</param>
/// <param name="Form">What was typed, when the form is shown again after a refusal.</param>
public sealed record SignupPageVm(
    EventInstance Event,
    EventType Type,
    long Count,
    bool Open,
    Signup? Mine,
    string? EditToken,
    string PageUrl,
    Kingshot_Utils.Security.RecaptchaWidget? Recaptcha,
    string? Notice,
    SignupInput? Form,
    bool LineupPublished
);
