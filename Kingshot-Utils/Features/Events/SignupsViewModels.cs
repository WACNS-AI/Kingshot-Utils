using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Events;

/// <summary>One event on the public list.</summary>
public sealed record SignupListItem(EventInstance Event, EventType Type, long Count, bool Open, long Waiting = 0);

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

/// <summary>An entry this browser remembers (a <c>ks_sv_</c> cookie) that is not bound to the visitor's account.</summary>
public sealed record DeviceEntry(EventInstance Event, EventType Type, Signup Signup);

/// <summary>My sign-ups page. <see cref="Entries"/> is one page of the account's entries; <see cref="Device"/> lists the cookie-only ones.</summary>
public sealed record MySignupsVm(bool SignedIn, long? UserId, bool Past, Paged<MySignup> Entries, IReadOnlyList<DeviceEntry> Device, DateTime NowUtc);

/// <summary>The one-tap card of a signed-in member with a linked player.</summary>
/// <param name="Answers">Last time's answers (hours as UTC hours), or an empty input when there are none.</param>
/// <param name="HoursSummary">The saved hours as spans in the member's zone; empty when none.</param>
/// <param name="NeedsHours">The type asks for hours and there is no history: the form opens and there is no one tap this time.</param>
/// <param name="Decision">What <c>signups.join</c> says for this member; when not allowed the button stays, switched off, with the first reason under it.</param>
public sealed record QuickJoinVm(
    string? Name,
    string GovernorId,
    int? Kid,
    string? AllianceTag,
    SignupInput Answers,
    string HoursSummary,
    bool NeedsHours,
    EligibilityDecision Decision
);

/// <summary>What the sign-up page says about the waitlist.</summary>
/// <param name="Waiting">Entries waiting.</param>
/// <param name="Full">The event has a cap and every place is taken.</param>
/// <param name="CanJoin">Full, the type has a waitlist and it has room: the button reads "Join waitlist".</param>
/// <param name="Position">The visitor's place when their entry is waiting (1 is promoted first); null otherwise.</param>
/// <param name="ByPower">Promotion goes by power, so the place is shown as "#3 by power".</param>
public sealed record WaitlistVm(long Waiting, bool Full, bool CanJoin, int? Position, bool ByPower);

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
    bool LineupPublished,
    QuickJoinVm? Quick = null,
    AvailabilityGridVm? Grid = null,
    bool SignedIn = false,
    bool Linked = false,
    WaitlistVm? Waitlist = null
);
