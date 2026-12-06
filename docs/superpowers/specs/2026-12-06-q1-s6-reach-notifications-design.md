# Q1 S6: Reach and notifications (2026-12-06)

- **Status:** Draft for review
- **Roadmap IDs:** G1 (PWA), G2 (web push), G3 (Discord webhooks, bot-ready), G7 (copy for chat), C2 (remind me, `.ics`, calendar feed), F4 delivery side (new-code alerts, "auto-claimed for you" receipts). Prepares G4/G5 (Q3 bots) and G6 (Q2 email) by making them extra channels.
- **Overhaul plan sections:** §3 F2 (notifications layer), §4.9 (remind me, add to calendar), §4.10 (lineup notice), §4.12 (code notices), §5 (admin "Notifications"), §9 decisions on bots and webhooks.
- **Depends on:** `2026-12-06-q1-s1-me-and-access-design.md` (`IMeAccessor`/`MeContext`, `IPlayerPrivacy`, feature keys, `RateKeys`), `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md` (`IScheduleService`, `ScheduleItem`, `ISettings` catalog, schedule events), `2026-12-06-q1-s3-navigation-search-changelog-design.md` (Notifications link in the avatar menu, `ChangelogEntryPublished`).
- **Used by:** S9 Home (push prompt reads `PushSubscriptionStore.CountForUserAsync`, links to `/notifications/settings`), S4 (raises `TargetAlertRaised`, registers chat sources), S5 (`KvkRanksCaptured`), S7 (reminder button via `IReminderService`, `.ics` link, copy-for-chat button, raises `SignupPromoted`, `SignupWaitlisted`, `GiftCodeAutoClaimed`), S8 (admin "Needs you" reads broken channels through `INotifyHealth`).

---

## 1. Goal and success checks

After this ships, a player can:

1. Install the site on a phone ("Add to Home screen") and open it again with the app icon, even on a weak connection. Offline, they see a clear offline page, not a browser error.
2. Open **Notifications**, pick which alerts they want, turn on push on this device, and set quiet hours in their own time zone.
3. Get a push when a new gift code drops, when their lineup is posted ("You're in Team B, row 3"), when an event they signed up for starts soon or moves, and when a code was auto-claimed for them.
4. Tap **Remind me** on any schedule item (S7 button, this spec's service) and get a reminder at the lead time they chose.
5. Add one event to their calendar (`.ics`), or subscribe to one personal calendar feed that updates itself, and revoke that link at any time.
6. Tap **Copy for chat** on codes, schedule items and lineups and paste a message that looks right in WhatsApp, LINE or KakaoTalk.

An officer (verified R4/R5) or the owner can:

7. Paste a Discord webhook URL for their alliance, pick which alerts it receives, send a test, and see when it last worked.

The owner can:

8. Switch every channel on or off, generate VAPID keys in admin, edit message templates in English and Arabic, and read a send log. Nothing is baked into code.

Success checks (measurable after release): push opt-in rate per active signed-in user, push delivery success rate (target above 95% excluding dead endpoints), median time from `GiftCodePublished` to first push under 60 s, zero messages sent inside a user's quiet hours.

Non-goals (Q1): email delivery (G6, Q2), our own Discord and Telegram bots (G4/G5, Q3; the channel model is ready for them), anonymous push without an account, per-alliance event ownership (comes with the alliance workspace), SMS.

---

## 2. Current state (what exists and what is wrong)

| Area | Today | Problem |
|---|---|---|
| Domain events | `IDomainEvent`, `IDomainEventHandler<T>`, `InProcessDomainEventPublisher` (`DomainEvents/`). Handlers run one by one in a fresh scope; a failing handler is logged and skipped. | Seven event types exist; only two have handlers (see list below). |
| Event types in code | `GiftCodePublished` (`Features/GiftCodes/GiftCodePublished.cs`), `EventScheduled` and `EventStartingSoon` (`Features/Events/EventStore.cs`), `LineupPublished` (`Features/Events/LineupService.cs`), `BearHuntResultsSaved` (`Features/BearHunt/BearHuntStore.cs`), `RemovalRequested` (`Features/SitePages/RemovalRequested.cs`), `SiteSettingsChanged` (`Settings/SiteSettingsChanged.cs`). | Comments say "a bot would announce it", "push delivery comes later". Nothing does. |
| Handlers | `QueueOnGiftCodePublished` (`Features/GiftCodes/Redeem/GiftCodeRedeemJobs.cs`) queues auto-redeem. `SettingsSnapshot` handles `SiteSettingsChanged`. | `EventScheduled`, `EventStartingSoon`, `LineupPublished`, `BearHuntResultsSaved`, `RemovalRequested` have **no handler**. `EventStartingSoon` is raised once a minute by `EventScheduleJob` and goes nowhere. |
| Raise points | `GiftCodeStore` (3 places), `EventStore.CreateAsync`, `EventScheduleJob.TickAsync`, `LineupService.SetPublishedAsync` (raises every time the lineup is published, even a re-publish), `BearHuntStore` (every write that changes results), `PlayerRemovals`. | `EventScheduled` has no "created by repeat rule" flag, so a handler cannot skip the daily auto-created ones. Re-publish and repeated hunt edits would spam without dedup. |
| Auto-redeem outcome | `gift_code_redemptions.status` (`queued, success, already, invalid_id, rejected, failed, manual`) written by `GiftRedeemService.SetRowAsync`. | No event when a row reaches a final status, so no receipt. |
| Claims | `GovernorClaimStore.ApproveAsync` and `RejectAsync` (`Features/Accounts/GovernorClaims.cs`) | No event; the user must come back to the page to learn the result. |
| Web app manifest | `BrandController` (`Features/SitePages/Controllers/BrandController.cs`, `[AllowAnonymous]`, `ResponseCache` 1 h) serves `/site.webmanifest` from code (name from site settings, 192 and 512 icons, `purpose "any maskable"` on both, theme colour). Layout links it (`Views/Shared/_Layout.cshtml` line 37). | No service worker, no offline page, no maskable-safe icon, no shortcuts, no `id`, `lang`, `dir`. The browser does not offer install. |
| Static files | `wwwroot/img/k/icon-192.png`, `icon-512.png`, `apple-touch-icon.png`, `favicon.svg`, `mark.svg`. `Program.cs` uses `MapStaticAssets()`; `VersionedAssetCaching` marks `?v=` files immutable. | A service worker file must NOT be immutable and must be served from the root. |
| CSP | `Security/SecurityHeaders.cs`: `script-src 'self'`, `connect-src 'self'`, no inline scripts. | Fine for a same-origin service worker. No change except none. The page has no inline script, so registration lives in a module file. |
| Discord | Only an OAuth sign-in provider (`Features/Accounts/ProviderOptionsSetup.cs`). | No webhook code. |
| Secrets | `Secrets/SecretProtector.cs` with `SecretPurposes` (`MightPulseKey`, `OAuthClientSecret`, `RecaptchaSecret`, `GiftRedeemProxies`). | Right tool for VAPID private key and webhook URLs; needs four new purposes, one per kind of secret so a leak of one key purpose cannot open another: `PushVapidPrivate` (`secret.push-vapid`), `PushEndpoint` (`secret.push-endpoint`, endpoint and keys), `NotifyTargetSecret` (`secret.notify-target`, webhook URLs and later bot channel credentials), `CalendarFeedToken` (`secret.calendar-token`). |
| Calendar | None (`grep` finds no `.ics`). | |
| Copy button | `Views/Shared/K/_CopyButton.cshtml` copies one value (`data-copy`) for a governor ID or coordinates. | No formatted multi-line share for chat apps. |
| Logs that see URLs | `Traffic/RequestLog.cs` stores the raw request path; `Diagnostics/ErrorLog.cs` stores the path of a failed request; `Diagnostics/RequestDeadline.cs` logs `Request.Path` in its warnings; `Diagnostics/DbLoggerProvider.cs` stores every log line at Information and above in `app_log` after `Redact.Text`; `IHttpClientFactory` logs "Start processing HTTP request {method} {uri}" at Information (appsettings `Default: Information`; .NET hides the query, not the path); `Diagnostics/Telemetry.cs` adds `AddHttpClientInstrumentation()` and `AddAspNetCoreInstrumentation()` (span attributes `url.full`, `url.path`). `Diagnostics/Redact.cs` hides query-string and credential forms only. | A calendar token in an incoming path, and a Discord webhook token or push endpoint in an outgoing URL, would all be stored in clear. Section 6.14 fixes all of these. |
| Time zone | S1 adds `user_locale.time_zone_id`. | Quiet hours need it; nothing uses it yet. |

---

## 3. Design overview

One pipeline, many channels:

```
Domain event ──> Handler (cheap, O(1)) ──> INotifier.PublishAsync(Intent)
                                              │ writes one notification_message
                                              ▼
                              FanoutJob (leader, every 5 s)
                      resolves audience → delivery rows (per user, per channel)
                      and alliance targets (Discord webhook now, bots later)
                                              ▼
                              DeliveryJob (leader, every 5 s)
          dedup → quiet hours → batching → caps → INotificationChannel.SendAsync → status
```

Decisions:

- **D1. Handlers never fan out.** They write one message row and return. Fan-out and sending are jobs, so a code that reaches 5,000 users cannot slow the admin request that published it.
- **D2. Text is stored as a resource key plus arguments**, never as rendered text. It is rendered at delivery time in the recipient's culture (or the target's cultures), so Arabic users get Arabic and RTL is handled per channel. Admin template overrides (section 6.8) replace the resource text per type and language.
- **D3. In-app inbox is a channel like the others** (`inapp`). It always receives, ignores quiet hours, and is what the Notifications page shows.
- **D4. Channels are plug-ins** (`INotificationChannel`, registered in DI). Q1 ships `inapp`, `push`, `discord_webhook`. Q3 adds `discord_bot` and `telegram_bot` as new classes plus a row in the channel table; no change to the Notifier. Each channel has its own admin on/off switch, and a message can go to several channels at once.
- **D5. Nothing sensitive in any message.** No shield/burn state, no locations, no power numbers of other players, no governor IDs, no emails. A message may contain: public codes, event names and times, the recipient's own slot, and a player's display name only when `IPlayerPrivacy` allows it (surface `Notification`, always "drop").
- **D6. Never self-pause.** Following the project rule for sources, a failing channel or webhook is logged and shown; it is never switched off by the system. Only the owner (or the target's officer) turns it off. Permanent errors for one delivery are not retried.
- **D7. Push needs an account in Q1.** The user and their preferences are keyed by user id. Signed-out visitors can install the PWA and use `.ics` for single items but cannot subscribe to push or a feed.

---

## 4. User-facing design

### 4.1 Event catalog: every event and what it sends

This is the complete list of event types in code today, plus the new ones this spec or its siblings add. "Type" is the notification type key (section 6.2).

| Event (owner) | Exists | Handler (new, in `Features/Notifications/Handlers/`) | Type key | Recipients | Message (English default) |
|---|---|---|---|---|---|
| `GiftCodePublished` (GiftCodes) | yes | `NotifyOnGiftCodePublished` (the existing `QueueOnGiftCodePublished` stays) | `gift.code.new` | Every user who has the type on for a channel, except users with active auto-redeem when `notify.giftcode.suppress_when_auto_claim` is on. Alliance targets with the type on. | Title "New gift code". Body "{code} · expires {when}" (or "no expiry listed"). Link `/gift-codes`. Several codes within the batch window become "3 new gift codes: A, B, C". |
| `GiftCodeExpiringSoon` (new, raised by `GiftCodeExpiryReminderJob`) | no | `NotifyOnGiftCodeExpiring` | `gift.code.expiring` | Users with the type on who have not claimed it (no `success` or `already` redemption for their governor). | "Code {code} expires in {n} h." |
| `GiftCodeAutoClaimed(GovernorId, CodeId, Code, Outcome, OccurredUtc)` (S7, raised by the redeemer once per code and governor when a **queue** redemption reaches a final status: `success`, `already`, `rejected`, `invalid_id`, `manual`) | no (S7-i) | `NotifyOnGiftCodeAutoClaimed` | `gift.autoclaimed` | The account that holds the governor (`GovernorLinkStore.HolderOfAsync`). None if nobody holds it. **Coalesced per user**: one message per code, one delivery per user, merged across codes by the type's batch window (`notify.type.gift.autoclaimed.batch_seconds`, 300), because one new code can finish thousands of rows in a few minutes. | `success`: "Claimed {code} for you." `already` (only if `notify.receipts.include_already`): "{code} was already claimed." `invalid_id`: "We could not claim {code}: check your governor ID." `rejected`/`manual`: "Could not claim {code} automatically: {reason}. Open the page to try." Batched: "Auto-claimed 3 codes for you: A, B, C". |
| `EventScheduled` (Events) | yes, add `FromRule` flag | `NotifyOnEventScheduled` | `event.new` | Per scope setting (section 4.2). Skipped when `FromRule` and `notify.event_new.include_rule_created` is off (default off). | "New event: {name}, {when}. Sign up." |
| `EventStartingSoon` (Events, `EventScheduleJob`) | yes | `NotifyOnEventStartingSoon` | `schedule.starting` | Members signed up for the event, plus users whose scope setting includes it, plus alliance targets. | "{name} starts in {n} min." Link to sign-up page. |
| `ScheduleItemStartingSoon` (S2, `ScheduleReminderJob`) | S2 | `NotifyOnScheduleItemStartingSoon` | `schedule.starting` | Scope by `ScheduleItem.Kid` and `Aid`; see 6.4. | Same text, title from the item. |
| `EventRescheduled` (S2) | S2 | `NotifyOnEventRescheduled` | `schedule.rescheduled` | Members signed up for the event, and holders of explicit reminders for it (their reminder is moved). | "{name} moved to {new time}." |
| `LineupPublished` (Events) | yes | `NotifyOnLineupPublished` | `lineup.published` | Each placed member with a linked account: their own slot. Signed-up members who are not placed (`event_signups.state = 'in'` from S7-e on): "not placed". Alliance targets: link only, no names. | "Lineup posted for {name}. You're in Team {team}, row {row}." (captain: "You're captain of Team {team}."). Not placed: "Lineup posted for {name}. You are not in it this time." |
| `BearHuntResultsSaved` (BearHunt) | yes | `NotifyOnBearHuntResults` | `bear.results` | Users whose governor has an entry in the hunt (expected or joined): "Results are in. Your rank: {n}" (rank only if present). Alliance targets: "Bear Hunt results: {joined} joined, total damage {n}". | Deduped per hunt for `notify.dedupe.bear_results_minutes` (default 120) because every edit raises the event. |
| `KvkDayEnded` (S2) | S2 | `NotifyOnKvkDayEnded` | `kvk.day.ended` | Users whose `MeContext.Kingdom.Kid` equals the event kingdom; targets with that kingdom. | "KvK day {day} ended: {won/lost}, {home} to {opponent}." |
| `KvkRanksCaptured` (S5) | S5 | `NotifyOnKvkRanksCaptured` (only when `Final`) | `kvk.ranks.final` | Same as above. Off by default for push; on for in-app. | "Final standings for day {day} are in." |
| `TargetAlertRaised(UserId, TargetId, EventId, AlertKind, EntityKind, Key)` (S4, raised by `TargetAlertMatcher`; ids and keys only, no text) | no (S4-k) | `NotifyOnTargetAlertRaised` (PR S6-10) | `target.alert` | The one user. The handler reads the change with S4's `IChangeFeed.ByIdAsync(EventId)` (one row); null (deleted or opted out) means no message. Push is skipped past S4's `targets.alerts_per_user_per_day`. | The change sentence from S4 §4.3 with the target's name, e.g. "{name}: power fell 12% (-190M)". Batched into "3 of your targets changed". |
| `ClaimDecided(ClaimId, UserId, GovernorId, Approved, OccurredUtc)` (new, raised in `GovernorClaimStore.ApproveAsync` and `RejectAsync`) | no | `NotifyOnClaimDecided` | `claim.decided` | The claimant. | "Your claim was approved." / "Your claim was not approved: {note}." The note is the owner's own text; shown only in the inbox, never in push (push says "Your claim has an answer"). |
| `GovernorVerified` (S1) | S1 | `NotifyOnGovernorVerified` | `account.verified` | The user. In-app only by default. | "Your player is verified." |
| `GovernorLinked` (S1) | S1 | `NotifyOnGovernorLinked` | `account.welcome` | The user, once (dedupe `welcome:{userId}`), only if they have no push device. In-app. | "You can now get alerts. Turn them on." |
| `SignupPromoted(EventId, Code, TypeSlug, GovernorId, UserId?, StartsUtc, OccurredUtc)` (S7, raised by `SignupService.PromoteAsync` after commit) | no (S7-e) | `NotifyOnSignupPromoted` | `signup.promoted` | `UserId` when the row is bound to an account, else the account linked to `GovernorId`; none means no message (the page shows it). | "A place opened. You are in {event}." |
| `SignupWaitlisted(EventId, Code, GovernorId, UserId?, Position, OccurredUtc)` (S7, raised by `SignupService.SubmitAsync`) | no (S7-e) | `NotifyOnSignupWaitlisted` | `signup.waitlisted` | Same resolution as above. Type off by default (`notify.type.signup.waitlisted.enabled` = off). | "You are #{position} on the waitlist for {event}." |
| `ChangelogEntryPublished` (S3) | S3 | `NotifyOnChangelogPublished` | `site.changelog` | Everyone with the type on. Off for push by default. | "What's new: {title}." |
| `RemovalRequested` (SitePages) | yes | `NotifyOnRemovalRequested` | `admin.removal` | Users with role `owner` (`Roles.Owner`) who turned it on. Push and in-app only. Never to alliance targets. | "A player asked to be removed. Open the queue." (no governor ID in the message) |
| `PlayerOptedOut` (S1) | S1 | `CancelOnPlayerOptedOut` | none | No message. Deletes queued deliveries whose `subject_governor_id` matches. | |
| `GovernorUnlinked` (S1) | S1 | `CancelOnGovernorUnlinked` | none | No message. Deletes queued `gift.autoclaimed` deliveries for that user about that governor. | |

Events with no notification. They are handled inside their own spec and form the architecture test's ignore list (`NotificationCatalog.IgnoredEvents`); each entry names its real handler:

| Event (owner) | Handled by |
|---|---|
| `SiteSettingsChanged` (existing) | `SettingsSnapshot` and the S1, S3 caches |
| `SettingChanged`, `GameTableChanged` (S2) | settings and game-data caches (S2), S5 verdict cache |
| `UnmappedApiEventSeen` (S2) | S8 "Needs you" (through `IScheduleMappingQueue`) |
| `GovernorVerificationRevoked`, `PlayerOptOutReverted`, `EligibilityRuleChanged`, `UserLocaleChanged` (S1) | S1 caches (`MeSnapshotCache`, rule cache) |
| `ChangeEventRecorded`, `TargetAdded`, `TargetRemoved` (S4) | S4 `TargetAlertMatcher` and tracked-set caches (alerts go out through `TargetAlertRaised`) |
| `NotificationDeliveryFailed` (this spec) | S8 `NeedsYouCache` |
| `VerificationNeedsReview`, `VerificationAttemptPassed`, `VerificationAttemptFailed`, `ClaimFiled` (S8) | S8 `NeedsYouCache` (the user notice comes from S1's `GovernorVerified`) |

Rule: a new event type needs a row in one of the two tables above in the same PR. An architecture test (section 11) fails when a class implementing `IDomainEvent` is in neither `NotificationCatalog.HandledEvents` nor `NotificationCatalog.IgnoredEvents`. The canonical cross-spec list (event, raiser, handlers) is in `2026-12-06-q1-index.md`; a row whose raiser has not merged yet is registered by the raiser's PR.

### 4.2 Page: Notifications (`/notifications`)

Feature keys: `notifications.manage` (S1 list, audience `signed-in`) for the page; `notifications.push` (new, `signed-in`) for push; `notifications.alliance-channels` (new, `officer`) for webhook management; `schedule.feed` (S1, `signed-in`) for the calendar feed; `share.chat` (new, `everyone`) for copy-for-chat. Each needs English and Arabic `Feature.<key>.Name` and `.Description`.

Routes (controller `NotificationsController`, folder `Features/Notifications/`):

| Route | Purpose |
|---|---|
| `GET /notifications` | Inbox (default tab). Keyset-paged, 20 per page (`notify.inbox.page_size`). |
| `POST /notifications/read` | Mark one or all read. |
| `GET /notifications/settings` | Settings tab. |
| `POST /notifications/settings` | Save toggles, quiet hours, scope, lock-screen privacy. |
| `GET /notifications/push/config` | JSON: `{enabled, publicKey}` for the page script. |
| `POST /notifications/push/subscribe`, `POST /notifications/push/unsubscribe`, `POST /notifications/push/test` | Device management (antiforgery header, 6.8). |
| `POST /notifications/push/renew` | Service-worker renewal, authorised by the old endpoint (6.8). |
| `GET /notifications/alliance` | Alliance channels (officers). |
| `POST /notifications/alliance/targets`, `.../{id}/edit`, `.../{id}/test`, `.../{id}/delete` | Webhook management. |
| `POST /notifications/calendar/{regenerate,revoke,options}` | Feed token. |

The avatar-menu row "Notifications" (S3) shows a small unread count: `IInboxCounter.UnreadAsync(userId)` (cached 30 s, `notify.inbox.count_cache_seconds`), added to the shell model by this spec's PR 2 (one line in `ShellModelFactory`).

**Desktop layout (settings tab).** Two columns, 8/4. Left: "Choose your alerts". Right: "This device", "Quiet hours", "Calendar".

**Phone layout.** One column, order: This device, Choose your alerts (one card per type), Quiet hours, Calendar, Alliance channels. Toggles are 44 px targets. The matrix becomes cards: type name, one line of help, a toggle per available channel.

Sections and wording (English; all text is resource keys `Notify.*`, with Arabic):

1. **This device**
   - Title "This device". Status line by state:
     - Not supported: "This browser can't receive push alerts. You can still read alerts here."
     - iPhone/iPad, not installed: "On iPhone, add this site to your Home Screen first, then turn alerts on." with a short "How" sheet (Share, Add to Home Screen).
     - Not asked: button "Turn on alerts on this device". Tapping first shows our own sheet "Pick what you want, then allow it in your browser." with the default toggles, and only then calls `Notification.requestPermission()`.
     - Blocked: "Alerts are blocked in your browser settings. Allow them for this site, then come back."
     - On: "Alerts are on for this device." Buttons "Send a test" and "Turn off".
   - "Your devices" list: label (browser and OS, never the IP), "last worked {date}", "Remove". Max `notify.push.max_per_user` devices (default 5); the oldest is replaced.
   - "Install app" button when the browser fired `beforeinstallprompt`; hidden once installed.
2. **Choose your alerts**: rows grouped as Gift codes, Events and schedule, Sign-ups and lineups, KvK, Bear Hunt, My targets, Account, Site. Columns: **In app**, **Push**. Q3 adds "Discord DM", "Telegram"; Q2 adds "Email". A column shows only when its channel is switched on in admin. A row shows only when the user can use the related feature (gate `Allowed`). Each row has a one-line help text. Rows with an extra choice show an inline select: `schedule.starting` and `event.new` have **Scope**: "Only events I signed up for" (default), "My kingdom", "All events".
3. **Quiet hours**: switch "Pause push during quiet hours", two time fields "From" (default 23:00) and "To" (default 07:00), and the line "Time zone: {zone} (change in Account)". Help: "In-app alerts still arrive. Push waits until quiet hours end and is skipped if it is out of date by then."
4. **Privacy**: switch "Hide details on my lock screen" (push says "You have a new alert").
5. **Calendar**: see 4.5.
6. **Alliance channels** (only if the user is an officer of their alliance or the owner): see 4.4.

Saving: a normal form post with a "Saved" notice. Errors from validation show next to the field ("Pick a start and an end time").

**States**

| State | Shown |
|---|---|
| Loading | Server rendered; the push block shows a skeleton for under 300 ms while the script reads the service worker. |
| Empty inbox | "No alerts yet. When a code drops or your lineup is posted, it shows here." with a button "Choose your alerts". |
| Error (save fails) | Notice "Could not save. Try again." The form keeps the values. |
| Signed out | Gate notice "Sign in to choose your alerts." (`NeedsSignIn`). No preview. |
| Signed in, no access to a type | The row is hidden. |
| All channels off by owner | Page shows "Alerts are switched off on this site for now." and the inbox of past items still shows. |

**Inbox row**: icon by type, title, body, relative time ("5 min ago") with the full time in the user's zone and UTC as a tooltip, unread dot, the whole row is a link to the target page and marks read on open. Footer: "Alerts are kept for {n} days." (`notify.inbox.retention_days`). Button "Mark all read".

### 4.3 Install and the offline page

- Layout adds `<script type="module" src="~/js/k/pwa.js" asp-append-version="true">` next to core.js. It registers `/sw.js`, captures `beforeinstallprompt`, and exposes the install button hook.
- **Offline page** `GET /offline` (anonymous, localized, no data): "You're offline. Gift codes, times and lineups need a connection. Try again when you are back online." with a "Try again" button and the site mark. Cached by the service worker.
- **Update**: a new service worker installs and activates at once (`skipWaiting`, `clients.claim`), and deletes old cache names. Pages keep working because assets are fetched by their versioned URL.

### 4.4 Alliance channels (G3)

Page `/notifications/alliance` for the officer's own alliance (`IMeAccessor.IsOfficerOf(me, me.Alliance.Aid)`), or the owner (who can pick any alliance in admin, 8.2). Note (S1 review): `IsOfficer` and `IsOfficerOf` now also need a strong verification method (`me.officer_methods`); a player verified only by screenshot is Verified but not an officer, so this page and alliance Discord targets stay closed to them.

- List of targets: name, kind ("Discord webhook"), language(s), alerts it receives (chips), last success ("worked 2 h ago" or "failed 3 h ago: webhook not found"), buttons "Send test", "Edit", "Delete".
- **Add webhook** form: Name (free text, 40 chars), Webhook URL, Language (one, or "English and Arabic"), Alerts (checkboxes of types that allow alliance targets), Event types filter (optional multi-select; empty means all), Mention role id (optional, off by default). There is no failover field: pairing with a later bot in the same Discord channel is automatic (6.5).
- Help text: "In Discord: Server settings, Integrations, Webhooks, New webhook. Copy the URL and paste it here. Anyone with this URL can post to your channel, so we store it encrypted and never show it again."
- After save the URL is shown masked (`discord.com/api/webhooks/1234…/••••`). The save does a read-only `GET` on the webhook (no post) to check it exists; if it fails the form shows "Discord did not accept this webhook. Check that it is complete and not deleted." and nothing is saved. The `GET` answer names the Discord server and channel (`guild_id`, `channel_id`, `name`); they are stored in plain columns (not secret) and the list shows "Posts to #{channel name}".
- Only hosts on `notify.discord.allowed_hosts` are accepted; the URL must be `https`, no port, no user info, path `/api/webhooks/{numeric id}/{token}` or `/api/v{n}/webhooks/{numeric id}/{token}`, no query. The stored form is normalised to `https://discord.com/api/webhooks/{id}/{token}`.
- No access: gate notice "Only verified R4 and R5 members of your alliance can set this up." Signed-in but not linked: "Link and verify your player first." (S1 gates).
- Empty: "No channels yet. Add a Discord webhook to post codes, reminders and lineups for your alliance."

Discord message format (embed): title, description (2 to 4 short lines), URL, colour from `notify.discord.embed_colour` (default the v2 accent colour, the hex value of `--k-accent` in the default Night theme; v2 has no gold), footer = site name, timestamp. Times use Discord tags `<t:UNIX:F>` and `<t:UNIX:R>`, which every reader sees in their own zone. `allowed_mentions: {parse: []}` always, plus `roles: [id]` only when a role id is set. Arabic text gets an RLM at the start of each line when the target language is RTL.

### 4.5 Calendar: `.ics` and the personal feed (C2)

- **Add to calendar** on every schedule item and event page (S7 places the button; this spec supplies `GET /calendar/item.ics?key={ScheduleItem.Key}` anonymous, rate limited). File name `{slug}-{yyyyMMdd}.ics`.
- **Feed card** on the Notifications settings tab (feature `schedule.feed`):
  - State none: button "Create my calendar link". Text: "Subscribe once and your calendar app keeps the times up to date."
  - State active: the URL in a read-only field with Copy (`_CopyButton`), buttons "Open in calendar app" (`webcal://` link), "Add to Google Calendar" (`https://calendar.google.com/calendar/r?cid=` plus the webcal URL, encoded), "Create a new link (the old one stops working)", "Turn off".
  - Options: what the feed includes (checkboxes: My sign-ups and lineups [always on], KvK days of my kingdom, Kingdom events, Bear Hunt, Daily reset), and "Alarm before start" select (None, 5, 15, 30, 60 min; default `calendar.feed.default_alarm_minutes` = 15).
  - Warning line: "Anyone with this link can see your schedule. It never shows your name or ID."
- Routes: `GET /me/calendar/{token}.ics` (anonymous, token is the credential), `GET /me/calendar.ics` (signed-in, downloads a one-off copy).

### 4.6 Copy for chat (G7)

- Partial `Views/Shared/K/_CopyForChat.cshtml` takes `ChatShareRef(Kind, Key)`. It renders a button "Copy for chat". It opens the existing sheet (`K/_Sheet`) with choices **WhatsApp**, **LINE**, **KakaoTalk**, **Plain text**, **Discord**, and **Share…** (only where `navigator.share` exists). The last choice is remembered in `localStorage` and in `user_preference.chat_format` for signed-in users (new column, section 5.6).
- Tapping a choice fetches `GET /share/chat/{kind}/{key}?format=whatsapp` (JSON `{text, length}`), copies it, and shows "Copied. Paste it in WhatsApp." Extra buttons "Open WhatsApp" (`https://wa.me/?text=`) and "Open LINE" (`https://line.me/R/msg/text/?`) appear when the encoded text is under `share.chat.max_url_length` (default 1800); otherwise only Copy. KakaoTalk is copy only (no text link exists).
- Kinds built in Q1: `giftcodes` (all active codes), `giftcode` (one), `schedule-item`, `schedule-day`, `lineup` (names of placed players, opted-out players dropped), `bear-results` (summary). S4 registers `player-card`, `alliance-roster`, `kingdom-card` and `compare` through `IChatShareSource` (section 6.11; S4 §6.9). S5 adds no source in Q1.
- States: loading (button spinner, 3 s timeout), error "Could not prepare the text. Try again.", no access (the button is not shown when the source's gate is not `Allowed`; anonymous visitors only see kinds whose feature is `everyone`).

Format rules (`ChatFormatter`, one class, table-driven):

| Format | Bold | Lists | Links | Notes |
|---|---|---|---|---|
| WhatsApp | `*text*` | `• ` | bare URL (preview card from OG tags) | `_italic_` for the footer; code in ``` blocks only for code lists, to make codes easy to select |
| LINE | none (plain) | `・` | bare URL | Title in a line of its own, then a divider of `—` (24 chars); no markdown characters, because LINE shows them raw |
| KakaoTalk | none (plain) | `- ` | bare URL | Keep lines under 40 characters where possible; blank line between blocks |
| Plain | none | `- ` | bare URL | |
| Discord | `**text**` | `- ` | `<URL>` hides the embed when `share.chat.discord_suppress_embed` is on | Times as `<t:UNIX:F>` |

Time text in chat apps cannot convert zones, so every time line shows UTC and each zone in `share.chat.time_zones` (default `UTC` and the sender's zone), for example "Sat 6 Dec, 18:00 UTC · 20:00 Cairo". RTL: when the culture is RTL each line starts with U+200F. Length: each format has a max (`share.chat.max_length.<format>`, default 3500); a longer text is cut at a line break with "… and {n} more, see {url}". Every message ends with the canonical short link and the site name.

---

## 5. Data model

Migration numbers are the global Q1 numbers from `2026-12-06-q1-index.md` (head before Q1 is `0051`). All tables `ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci`, times `DATETIME(6)` UTC.

### 5.1 `0064_notifications_core.sql` (S6-1)

```sql
CREATE TABLE notification_message (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    type_key VARCHAR(40) NOT NULL,
    dedupe_key VARCHAR(120) NOT NULL,
    scope ENUM('users','user','targets','owner') NOT NULL,   -- who the fan-out resolves
    scope_ref VARCHAR(120) NULL,                              -- e.g. event id, kid, user id
    args JSON NOT NULL,                                       -- culture-neutral arguments (codes, ids, times as UTC ISO)
    url VARCHAR(300) NULL,                                    -- site-relative
    subject_governor_id VARCHAR(20) NULL,                     -- the player the message is about (opt-out cancel)
    event_utc DATETIME(6) NULL,                               -- when the thing happens (for "is it still useful")
    expires_utc DATETIME(6) NOT NULL,                         -- after this a deferred delivery is dropped
    state ENUM('pending','fanned','cancelled') NOT NULL DEFAULT 'pending',
    created_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_notification_message_dedupe (type_key, dedupe_key),
    KEY ix_notification_message_state (state, created_utc),
    KEY ix_notification_message_subject (subject_governor_id)
);

CREATE TABLE notification_delivery (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    message_id BIGINT NOT NULL,
    channel VARCHAR(20) NOT NULL,                  -- inapp | push | discord_webhook | (later) discord_bot, telegram_bot, email
    user_id BIGINT NULL,                           -- user channels
    target_id BIGINT NULL,                         -- alliance/site targets
    args JSON NULL,                                -- per-recipient arguments (slot, status, rank)
    subject_governor_id VARCHAR(20) NULL,
    status ENUM('queued','deferred','sent','failed','skipped') NOT NULL,
    priority TINYINT NOT NULL DEFAULT 5,          -- copied from notify.type.<key>.priority at fan-out
    skip_reason VARCHAR(30) NULL,                  -- quiet, cap, expired, no_device, opted_out, off, permanent
    deliver_after_utc DATETIME(6) NOT NULL,        -- batch window and quiet-hours end
    attempts INT NOT NULL DEFAULT 0,
    last_error VARCHAR(200) NULL,
    sent_utc DATETIME(6) NULL,
    read_utc DATETIME(6) NULL,                     -- inapp only
    created_utc DATETIME(6) NOT NULL,
    KEY ix_delivery_due (status, deliver_after_utc, priority),
    KEY ix_delivery_cap (user_id, channel, sent_utc),
    KEY ix_delivery_inbox (user_id, channel, id),
    KEY ix_delivery_message (message_id),
    KEY ix_delivery_target (target_id, created_utc),
    KEY ix_delivery_subject (subject_governor_id),
    CONSTRAINT fk_delivery_message FOREIGN KEY (message_id) REFERENCES notification_message (id) ON DELETE CASCADE
);
-- One delivery per message, channel, recipient and subject player: the unique key is the dedup guard for fan-out retries.
-- The subject is part of the key so one account holding two governors gets one receipt (or lineup slot) per governor.
ALTER TABLE notification_delivery
    ADD COLUMN recipient_key VARCHAR(64) AS (COALESCE(CONCAT('u', user_id, ':', COALESCE(subject_governor_id, '')), CONCAT('t', target_id))) STORED,
    ADD UNIQUE KEY ux_delivery_once (message_id, channel, recipient_key);

CREATE TABLE notification_pref (            -- sparse: only what the user changed
    user_id BIGINT NOT NULL,
    type_key VARCHAR(40) NOT NULL,
    channel VARCHAR(20) NOT NULL,
    enabled BOOLEAN NOT NULL,
    PRIMARY KEY (user_id, type_key, channel),
    CONSTRAINT fk_notification_pref_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
);

CREATE TABLE notification_user_settings (
    user_id BIGINT NOT NULL PRIMARY KEY,
    quiet_enabled BOOLEAN NOT NULL DEFAULT FALSE,
    quiet_start_min SMALLINT NOT NULL DEFAULT 1380,    -- minutes after local midnight
    quiet_end_min SMALLINT NOT NULL DEFAULT 420,
    hide_details BOOLEAN NOT NULL DEFAULT FALSE,
    schedule_scope ENUM('mine','kingdom','all') NOT NULL DEFAULT 'mine',
    updated_utc DATETIME(6) NOT NULL,
    CONSTRAINT fk_notification_user_settings_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
);
```

The default start and end shown to the user come from settings (6.8); the column defaults only apply when a user saves the form without touching them, and the service always writes explicit values.

### 5.2 `0074_push_subscription.sql` (S6-4)

```sql
CREATE TABLE push_subscription (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    endpoint_hash CHAR(64) NOT NULL,          -- SHA-256 of the endpoint, for lookup and uniqueness
    endpoint_protected TEXT NOT NULL,         -- SecretProtector: the endpoint URL is a bearer capability
    p256dh_protected VARCHAR(400) NOT NULL,
    auth_protected VARCHAR(200) NOT NULL,
    key_fingerprint CHAR(16) NOT NULL,        -- which VAPID public key this was made for
    label VARCHAR(80) NULL,                   -- "Chrome on Android" (from the user agent, parsed; never raw)
    created_utc DATETIME(6) NOT NULL,
    last_ok_utc DATETIME(6) NULL,
    fail_count INT NOT NULL DEFAULT 0,
    UNIQUE KEY ux_push_endpoint (endpoint_hash),
    KEY ix_push_user (user_id),
    CONSTRAINT fk_push_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
);
```

A subscription whose endpoint answers 404 or 410 is deleted at once (the browser removed it; this is the push service's own signal, not self-pausing). Others only count failures; they are never auto-deleted for failures other than 404/410. Removing an account deletes its subscriptions (cascade).

### 5.3 `0079_notify_targets.sql` (S6-5; alliance channels, bot-ready)

```sql
CREATE TABLE notify_target (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    kind VARCHAR(24) NOT NULL,                 -- discord_webhook now; discord_bot, telegram_bot later
    scope VARCHAR(16) NOT NULL,                -- alliance | kingdom | site (checked in code; Q1 UI creates alliance and site)
    external_space_id VARCHAR(32) NULL,        -- Discord guild id / Telegram chat id (not secret)
    external_channel_id VARCHAR(32) NULL,      -- Discord channel id / Telegram topic id (not secret)
    external_name VARCHAR(100) NULL,           -- channel name shown in the UI
    aid BIGINT NULL, kid INT NULL, tag VARCHAR(20) COLLATE utf8mb4_bin NULL,   -- snapshot, refreshed when an officer opens the page
    name VARCHAR(40) NOT NULL,
    secret_protected TEXT NOT NULL,            -- webhook URL (or bot channel id + token reference later)
    secret_hint VARCHAR(60) NOT NULL,          -- masked text shown in the UI
    cultures VARCHAR(20) NOT NULL,             -- "en" or "en,ar" (at most 2)
    mention_role_id VARCHAR(24) NULL,
    event_type_ids JSON NULL,                  -- null or [] = all event types
    enabled BOOLEAN NOT NULL DEFAULT TRUE,
    created_by_user_id BIGINT NULL,
    created_utc DATETIME(6) NOT NULL,
    last_ok_utc DATETIME(6) NULL,
    last_error VARCHAR(200) NULL,
    last_error_utc DATETIME(6) NULL,
    fail_count INT NOT NULL DEFAULT 0,
    KEY ix_notify_target_aid (aid), KEY ix_notify_target_kid (kid),
    KEY ix_notify_target_channel (external_channel_id, kind)
);
CREATE TABLE notify_target_type (
    target_id BIGINT NOT NULL, type_key VARCHAR(40) NOT NULL,
    PRIMARY KEY (target_id, type_key),
    CONSTRAINT fk_ntt_target FOREIGN KEY (target_id) REFERENCES notify_target (id) ON DELETE CASCADE
);
```

`kind` and `scope` are free strings checked against registered `INotificationChannel` keys and the scope list, so adding Telegram, the Discord bot or kingdom-wide servers adds no migration. **Bot-ready by design:** a Q3 bot target is a row with `kind = discord_bot`, the same `external_space_id`/`external_channel_id` columns (filled from the bot's own install or slash command, `created_by_user_id` may be null) and `secret_protected` holding only what is secret for that kind (nothing for our own bot, whose token is a site secret; the bot token for a Telegram chat link). Because a webhook target already records its `channel_id` (from the save-time `GET`), the bot can find every existing webhook in a channel it joins with one indexed lookup, and pairing is automatic (6.5). Each kind has its own admin switch (`notify.channel.<kind>.enabled`), and each target its own `enabled`, so bots and webhooks are toggled separately and can work together.

### 5.4 `0087_calendar_feed.sql` (S6-7)

```sql
CREATE TABLE calendar_feed (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    token_hash CHAR(64) NOT NULL,            -- SHA-256 of the token
    token_protected VARCHAR(300) NOT NULL,   -- so the page can show the URL again
    kinds JSON NOT NULL,                     -- ["kvk","api","hunt","reset"]; sign-ups and lineups always included
    alarm_minutes SMALLINT NULL,
    created_utc DATETIME(6) NOT NULL,
    last_used_utc DATETIME(6) NULL,
    revoked_utc DATETIME(6) NULL,
    UNIQUE KEY ux_calendar_token (token_hash),
    KEY ix_calendar_user (user_id, revoked_utc),
    CONSTRAINT fk_calendar_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
);
```

Token: 32 random bytes from `RandomNumberGenerator`, base64url (43 characters). Regenerate = insert a new row and set `revoked_utc` on the old one. Revoked rows are deleted by the retention job after `calendar.feed.revoked_retention_days` (default 7).

### 5.5 `0085_user_reminder.sql` (S6-6)

```sql
CREATE TABLE user_reminder (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    item_key VARCHAR(120) NOT NULL,          -- ScheduleItem.Key (S2)
    starts_utc DATETIME(6) NOT NULL,         -- last known start; updated on EventRescheduled
    lead_minutes SMALLINT NOT NULL,
    title_snapshot VARCHAR(120) NOT NULL,    -- used only if the item can no longer be found
    sent_utc DATETIME(6) NULL,
    created_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_reminder_once (user_id, item_key, lead_minutes),
    KEY ix_reminder_due (sent_utc, starts_utc),
    CONSTRAINT fk_reminder_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
);
```

### 5.6 Other changes

- `user_preference` gets `chat_format VARCHAR(12) NULL` (migration `0088_user_pref_chat_format.sql`, S6-8, `ALGORITHM=INSTANT`).
- `EventScheduled` record gets `bool FromRule = false` (last parameter, default value, so existing callers compile); `EventStore.CreateAsync` passes `fromRule`.
- `notification_template` (admin overrides), in `0064_notifications_core.sql`: `(type_key, culture, title VARCHAR(120), body VARCHAR(300), updated_utc)` with primary key `(type_key, culture)`. Empty = use the resource default.
- Vapid keys and channel settings live in the settings catalog (S2 `ISettings`), the private key encrypted with `SecretPurposes.PushVapidPrivate`.

### 5.7 Retention

| Data | Kept | Setting |
|---|---|---|
| Inbox deliveries (in-app) | 30 days | `notify.inbox.retention_days` |
| Sent, failed and skipped deliveries (send log) | 14 days | `notify.log.retention_days` |
| Messages with no delivery left | deleted with the last delivery | |
| Expired reminders (`sent_utc` older than 2 days or start past) | 2 days | `notify.reminder.retention_days` |
| Dead push subscriptions | removed at 404/410 | |

A job `NotificationRetentionJob` (leader, hourly) deletes in batches of 1000 (`notify.retention.batch_size`). Data-reset and export classification (`Data/Reset`): `push_subscription`, `calendar_feed`, `notify_target` secrets are **excluded from backup exports** (they are credentials); counts only.

**Privacy catalog (S8 M2).** Each PR adds its `StoreDescriptor`s, and an `IPrivacyStore` for the user-clearable ones:

| Store | Kind, group | Retention | User-clearable (`IPrivacyStore`) |
|---|---|---|---|
| `notification_message` | Table, activity | with its last delivery | no (holds no user id) |
| `notification_delivery` | Table, activity | `setting:notify.inbox.retention_days` (inbox), `setting:notify.log.retention_days` (log) | yes: "Clear my alerts" deletes the user's in-app rows (`InboxPrivacyStore`) |
| `notification_pref`, `notification_user_settings` | Table, account | account | no (edited on the page) |
| `notification_template` | Table, not personal | | |
| `push_subscription` | Table, account | until removed (404/410) or account | yes: removes the user's devices (`PushDevicesPrivacyStore`) |
| `notify_target`, `notify_target_type` | Table, activity (alliance credential, `created_by_user_id`) | until deleted | no (officer page) |
| `user_reminder` | Table, activity | `setting:notify.reminder.retention_days` | yes (`RemindersPrivacyStore`) |
| `calendar_feed` | Table, account | until revoked, then `setting:calendar.feed.revoked_retention_days` | yes: revokes the feed (`CalendarFeedPrivacyStore`) |
| `user_preference.chat_format` | column of an existing account store | account | no |
| `ku.chat.format` | BrowserKey (localStorage), browser | until cleared | client side |
| `static-{version}` cache | BrowserKey (service-worker Cache Storage; static assets only, never HTML) | replaced on each worker update | client side |

`notification_template` (title and body per type and language) registers an `ILocalizedTextSource` `notify.templates` so S8's Languages page lists missing translations.

---

## 6. Services and logic

All under `Features/Notifications/` (core), `Features/Notifications/Channels/`, `Features/Notifications/Handlers/`, `Features/Calendar/`, `Features/Pwa/`, `Features/ShareChat/`.

### 6.1 Core interfaces

```csharp
public sealed record NotificationIntent(
    string TypeKey,
    string DedupeKey,
    NotifyScope Scope,                 // Users | User(userId) | Targets | Owner
    string? ScopeRef,
    IReadOnlyDictionary<string, object?> Args,
    string? Url,
    string? SubjectGovernorId,
    DateTime? EventUtc,
    DateTime? ExpiresUtc);             // null = type TTL from settings

public interface INotifier
{
    /// <summary>Writes one message row and returns. Idempotent on (TypeKey, DedupeKey) inside the type's dedupe window.</summary>
    Task<NotifyResult> PublishAsync(NotificationIntent intent, CancellationToken ct = default);
    // Cancels run as single SQL deletes of queued/deferred rows (no predicate delegates, which would load every pending row):
    Task<int> CancelBySubjectAsync(string governorId, CancellationToken ct = default);                  // PlayerOptedOut
    Task<int> CancelForUserAsync(long userId, string typeKey, string? governorId, CancellationToken ct = default); // GovernorUnlinked
    Task<int> CancelByDedupeAsync(string typeKey, string dedupeKey, CancellationToken ct = default);   // cancelled events
    /// <summary>Get-or-creates the message for (TypeKey, DedupeKey) with scope User and inserts that user's deliveries with
    /// per-recipient args, skipping fan-out. Used by receipts and other one-user types fired in bulk.</summary>
    Task<NotifyResult> PublishToUserAsync(NotificationIntent intent, long userId,
        IReadOnlyDictionary<string, object?> recipientArgs, CancellationToken ct = default);
}

public interface INotificationChannel
{
    string Key { get; }                              // "inapp", "push", "discord_webhook", later "discord_bot", "telegram_bot", "email"
    ChannelKind Kind { get; }                        // User or Target
    bool IsAvailable(NotifyChannelSettings s);       // admin master switch AND required config present
    ChannelLimits Limits { get; }                    // max text, rate hints
    Task<SendResult> SendAsync(RenderedMessage m, ChannelRecipient r, CancellationToken ct);
}

public enum SendOutcome { Sent, Retry, Permanent, Gone }   // Gone = delete the endpoint (push 404/410)
public sealed record SendResult(SendOutcome Outcome, string? Error, TimeSpan? RetryAfter);

public interface INotificationCatalog
{
    IReadOnlyList<NotificationType> Types { get; }
    NotificationType? Find(string key);
}
```

`NotificationType` (code defines identity and shape; every value below is a setting, section 8):

```csharp
public sealed record NotificationType(
    string Key, string Group, string FeatureKey,       // feature gate the recipient must pass
    bool AllowsTargets, bool UserSelectable,
    string TitleKey, string BodyKey, string? ManyBodyKey);  // ManyBodyKey renders a batch
```

Defaults per type and channel, TTL, batch seconds, dedupe minutes, quiet-hours bypass, priority, daily caps are all settings keyed `notify.type.<key>.<field>` (section 8). The catalog defaults in the table below are the seeded setting defaults, not constants in handlers.

| Type | In app | Push | Targets | Batch s | Dedupe min | TTL | Ignores quiet |
|---|---|---|---|---|---|---|---|
| `gift.code.new` | on | on | on | 120 | forever (key `code:{id}`) | code expiry, else 24 h | no |
| `gift.code.expiring` | on | off | off | 0 | forever | until expiry | no |
| `gift.autoclaimed` | on | on | off | 300 | forever | 48 h | no |
| `event.new` | on | off | on | 600 | forever | until start | no |
| `schedule.starting` | on | on | on | 0 | forever per `(item,lead)` | until start | no |
| `schedule.rescheduled` | on | on | on | 0 | 10 | until new start | no |
| `lineup.published` | on | on | on | 0 | 30 | until event end | no |
| `signup.promoted` | on | on | off | 0 | forever | until start | no |
| `signup.waitlisted` | off | off | off | 0 | forever | until start | no |
| `kvk.day.ended` | on | off | on | 0 | forever | 24 h | no |
| `kvk.ranks.final` | on | off | on | 0 | forever | 24 h | no |
| `bear.results` | on | on | on | 0 | 120 | 24 h | no |
| `target.alert` | on | off | off | 900 | 360 | 24 h | no |
| `claim.decided` | on | on | off | 0 | forever | 7 d | no |
| `account.verified` | on | off | off | 0 | forever | 7 d | no |
| `account.welcome` | on | off | off | 0 | forever | 30 d | no |
| `site.changelog` | on | off | off | 0 | forever | 7 d | no |
| `admin.removal` | on | on | off | 60 | forever | 7 d | no |

(The owner may flip "Ignores quiet" per type in admin; none ignore it by default.)

### 6.2 Handlers

Each handler is `IDomainEventHandler<T>` registered scoped, builds one `NotificationIntent`, and calls `INotifier.PublishAsync`. No handler reads many rows. Handlers that need per-recipient data (lineup slots, bear entries) put the *source id* in `ScopeRef` and the fan-out step reads the rows.

Dedupe keys: `code:{CodeId}`; `code-exp:{CodeId}:{leadHours}`; `claim:{ClaimId}`; `evt-new:{EventId}`; `starting:{EventId or ItemKey}:{LeadMinutes}`; `resched:{EventId}:{NewStartsUtc:unix}`; `lineup:{EventId}` (30-minute window, so a re-publish after edits within 30 minutes is silent and a later one goes out as the same type); `bear:{HuntId}` (window `notify.dedupe.bear_results_minutes`); `kvk-day:{Kid}:{Season}:{Day}`; `welcome:{UserId}`; `redeem:{CodeId}` (one message per code; one delivery per user and governor, because `recipient_key` includes the subject governor; section 6.3); `alert:{TargetId}:{EventId}`; `promoted:{EventId}:{GovernorId}`; `waitlisted:{EventId}:{GovernorId}`.

`NotifyOnGiftCodePublished` runs after `QueueOnGiftCodePublished`; order does not matter (they are independent), and a failure in one is logged and the other still runs (existing publisher behaviour).

### 6.3 Fan-out (`NotificationFanoutJob`)

Leader only (`IJobLeadership`), every `notify.fanout.tick_seconds` (default 5), takes up to `notify.fanout.batch` messages (default 20) in state `pending`.

1. **Resolve recipients** by scope:
   - `Users`: select user ids who pass the type's `FeatureKey` gate, who are not banned, and for whom the effective preference for each available channel is on. Query in pages of `notify.fanout.page_size` (default 500) by user id, so memory stays flat. The gate is applied by audience kind, not user by user: `everyone`/`signed-in` need no check; `plan:<key>` is a join to `user_plans`; `owner` is a join to `user_roles`; only `verified`/`officer` audiences fall back to `IAccessService.GateForAsync(key, me)` per user from the cached `MeContext` snapshot. `off` skips the message.
   - **Who gets which row.** An **in-app** row is created only for users seen within `notify.fanout.inapp_active_days` (default 45, from `users.last_seen_utc`); an account that has not opened the site for longer finds nothing it missed, which is fine for codes and news that expire anyway. Personal types (`User` scope: receipts, lineups, claims, reminders) ignore this filter. A **push** row is created only for users with at least one `push_subscription` (a join, not a later `skipped(no_device)`). This keeps a new code at roughly "active users + devices" rows instead of one row per account ever made.
   - Type-specific narrowing: `schedule.*` by scope (6.4); `lineup.published` from `event_lineup_slots` and `event_signups` joined to `governor_links` (from S7-e on, only `event_signups.state = 'in'`: waitlisted and withdrawn rows get no lineup notice); `bear.results` from `bear_hunt_entries` joined to `governor_links`; `kvk.*` by `MeContext.Kingdom.Kid`; `gift.code.new` drops users with an active auto-redeem registration (`gift_code_players` joined to `governor_links`, not paused) when `notify.giftcode.suppress_when_auto_claim` is on.
   - `User`: the one user. `Owner`: users with `Roles.Owner`.
   - `Targets`: see 6.5.
2. **Opt-out**: remove any recipient whose `subject_governor_id` is opted out (`IPlayerPrivacy.IsOptedOutAsync`, surface `Notification`).

**Missed events (reconcile).** Domain events are in-process (`InProcessDomainEventPublisher`): a restart between the database commit and the handler loses the event. For the one alert people rely on most, the fan-out job also runs a cheap sweep once a minute: active gift codes (`gift_codes.status = 'active'`) with `published_utc` in the last `notify.giftcode.reconcile_minutes` (default 60) that have no `notification_message` with `(gift.code.new, code:{id})` get one published now (the unique key makes a race with the real handler harmless). Other types are not swept: a missed lineup or reminder is visible on its page.
3. **Effective preference** = user's `notification_pref` row, else the type's admin default for that channel. `UserSelectable=false` types ignore user rows.
4. **Insert delivery rows** (`INSERT IGNORE` on `ux_delivery_once`) with `status='queued'` and `deliver_after_utc = now + batch seconds`. The in-app row is always created when the type's in-app default or user pref is on.
5. Mark the message `fanned`.

Receipts (`gift.autoclaimed`) are different: `NotifyOnGiftCodeAutoClaimed` runs for each `GiftCodeAutoClaimed` (S7: one per code and governor, queue redemptions only). It finds the account via `GovernorLinkStore.HolderOfAsync` (an in-memory cache of 60 s, `notify.holder_cache_seconds`), then calls `INotifier.PublishToUserAsync` which get-or-creates the one message `redeem:{CodeId}` (scope `user`, in-memory cache of the message id) and inserts delivery rows for that user with `args = {outcome, governorId}`. No per-player message rows. Final statuses only; `queued` is never announced.

### 6.4 Schedule scope and explicit reminders

For `schedule.starting` and `event.new` the audience is the union of:

1. **Explicit**: users with a `user_reminder` for the item (handled by `ReminderDispatchJob`, below, not by the generic path, so they get their own lead time and no duplicate).
2. **Signed up**: users whose linked governor has an `event_signups` row with `state = 'in'` for the event (owner events; the filter applies from S7-e, which adds the column) or a hunt entry. Always included when the user has the type on.
3. **By scope setting** (`notification_user_settings.schedule_scope`): `mine` adds nothing; `kingdom` adds items whose `ScheduleItem.Kid` equals the user's kingdom or is null; `all` adds every item.
   An item with `Aid` set reaches only members of that alliance (and targets of it). An item with `Aid` null reaches targets whose `kid` equals `Kid` or when `Kid` is null.

The generic path and an explicit reminder for the same item dedupe by `recipient_key + (item_key, ~30 min)`: `ReminderDispatchJob` writes the delivery with dedupe `starting:{ItemKey}:{leadMinutes}`; the generic one uses the S2 lead; if both exist for one user within `notify.reminder.dedupe_minutes` (default 15) the later one is `skipped(duplicate)`.

**`ReminderDispatchJob`** (leader, tick 60 s `notify.reminder.tick_seconds`): select `user_reminder` where `sent_utc IS NULL AND starts_utc - lead <= now AND starts_utc > now - graceMinutes` (`notify.reminder.grace_minutes` = 5). For each, re-read the item with `IScheduleService.FindAsync(itemKey)` (S2 §6.1). If the item is gone or cancelled, send nothing and set `sent_utc`. If its start changed, update `starts_utc` and wait. Otherwise publish an intent of type `schedule.starting` scoped to the user, set `sent_utc`. Limit per user: `notify.reminder.max_per_user` (default 50 open reminders).

Service for S7's button:

```csharp
public interface IReminderService
{
    Task<ReminderState> GetAsync(long userId, string itemKey, CancellationToken ct);       // for button state
    Task<ReminderResult> SetAsync(long userId, string itemKey, int leadMinutes, CancellationToken ct); // lead must be in notify.reminder.lead_choices
    Task ClearAsync(long userId, string itemKey, int? leadMinutes, CancellationToken ct);
}
```

Endpoint `POST /notifications/reminders` (antiforgery, signed in, `RateKeys.For`) with `{itemKey, leadMinutes}`. Button text: "Remind me" then a small menu "5 min before, 15 min, 30 min, 1 hour" (`notify.reminder.lead_choices`, default `5,15,30,60`). After setting: "Reminder set for {when}". If the user has no push and no in-app on: the button also shows "Turn on alerts" link. Reminders for past items are refused ("This already started").

### 6.5 Targets and failover (bot-ready)

Target resolution for a message with `Targets` scope:

1. Load enabled `notify_target` rows that have the type in `notify_target_type`, whose channel kind is available (admin switch), and whose filters match: kingdom/alliance per 6.4, `event_type_ids` contains the event's type id (or is empty).
2. Opt-out: a message with a player subject never goes to targets.
3. **Same channel, one post.** Targets that share `external_channel_id` (the same Discord channel) form a group; targets without a channel id are their own group. In a group, targets are ordered by `notify.target.kind_order` (default `discord_bot,discord_webhook`, then id); the first enabled one is tried; if its delivery ends `failed` with `Permanent` or after the last retry, the next in the group gets a fresh delivery (`skip_reason` on the failed one explains). So in Q3 a bot and an existing webhook in the same channel never double-post: the bot posts, the webhook is the automatic fallback. Targets in different channels all post. The owner can turn grouping off (`notify.target.group_by_channel`, default on) to make every target post.
4. One delivery per target. Rate: at most `notify.target.max_per_minute` (default 20) posts per target; a gift-code wave is coalesced (batch seconds) before that applies.

### 6.6 Delivery (`NotificationDeliveryJob`)

Leader only, every `notify.delivery.tick_seconds` (default 5). Each tick takes due rows `status IN ('queued','deferred') AND deliver_after_utc <= now`, up to `notify.delivery.batch` (default 200), ordered by message priority then id. Steps per row group:

1. **Expiry**: if `now > message.expires_utc`, `skipped(expired)`.
2. **Channel availability**: if the channel is off in admin, `skipped(off)`. (The row is kept for the log; turning the channel on later does not resend.)
3. **Quiet hours** (user channels except `inapp`): compute the user's local time from `user_locale.time_zone_id` (S1), else `me.default_time_zone`, using `TimeZoneInfo` with IANA ids. If quiet is enabled and `local ∈ [start, end)` (wrapping over midnight when start > end): unless the type ignores quiet, set `deliver_after_utc` to the next end of the window and `status='deferred'`. At wake-up the expiry check in step 1 drops it if it is out of date. Spec edge: start equal to end means "no quiet hours".
4. **Daily cap** (push, bots): count of `sent` rows in the last 24 h for the user and channel; at or over `notify.cap.<channel>.per_user_per_day` (default push 20) the row becomes `skipped(cap)`; the in-app copy remains.
5. **Batching**: rows for the same user, channel and type that are due in this tick are merged: if the type has `ManyBodyKey` and more than one row, render one message with `count` and the first `notify.batch.max_items` (default 5) items and "and {n} more"; all merged rows get the same status. Rows with `batch seconds = 0` are never merged.
6. **Render** (section 6.7) and **send** through the channel. Push: for each of the user's subscriptions. The delivery is `sent` if at least one subscription accepted it, `failed` if all failed.
7. **Result handling**: `Sent` sets `sent_utc`; `Retry` increments `attempts` and sets `deliver_after_utc = now + delay[attempts]` (`notify.retry.delays_minutes`, default `1,5,30`; max `notify.retry.max_attempts` default 4; honours `Retry-After`); `Permanent` sets `failed` with the error; `Gone` deletes the subscription and counts as a skipped device.
8. **Targets**: update `notify_target.last_ok_utc` or `last_error`, `fail_count`. No automatic disabling. If a target's last 5 deliveries failed permanently, the "Needs you" feed (S8) lists it via `INotifyHealth.BrokenTargetsAsync` (threshold `notify.health.target_failures`, default 5).

In-app rows need no send step: they are `sent` the moment they are due (`sent_utc` = `deliver_after_utc`) so the inbox shows them in order.

### 6.7 Rendering and templates

`INotificationRenderer.Render(type, args, culture, channel, hideDetails)`:

- Title and body come from the template override (`notification_template`) for `(type, culture)` if non-empty, else the resource keys in `SharedResource` (English and Arabic ship together; a test checks every type has both). Placeholders are `{name}` style filled from args; unknown placeholders are left out, never shown raw.
- Times: `RenderedMessage` carries `EventUtc`. In-app and push format it in the user's zone and culture; Discord uses `<t:UNIX:F>`.
- `hideDetails` (user lock-screen setting, or admin default `notify.push.hide_details_default`): push title becomes the site name and the body "You have a new alert"; the real text stays in the inbox.
- Length limits per channel: push title 60 and body 140 characters (`notify.push.max_body`), Discord embed per Discord limits. Cut at a word, add "…".
- Arabic: `dir="rtl"` in the inbox, push payload carries `lang` and `dir`, Discord lines start with RLM when the target culture is RTL. Numbers follow the site's existing number formatting (`NumberHtmlExtensions`).
- A render error (missing arg) falls back to the type's plain title and logs; a delivery is never lost to a template mistake.

### 6.8 Web push (G2)

- **Implementation (decided): in-house, no third-party package**, behind `IWebPushSender` so tests use a fake. The `WebPush` NuGet package (web-push-csharp) was rejected: unmaintained since 2021 and it pulls `Portable.BouncyCastle` 1.9 (deprecated, flagged by NuGet audit for known CVEs) plus Newtonsoft. .NET 10 has every piece in the box: `ECDiffieHellman` (P-256) for the per-message key agreement, `HKDF` for RFC 8291 key derivation, `AesGcm` for the `aes128gcm` content coding (RFC 8188, one record), and `ECDsa.SignData` (default IEEE P1363 output, which is the JWS ES256 form) for VAPID (RFC 8292). About 200 lines in `Features/Notifications/Push/WebPushCrypto.cs`, unit-tested against the worked example in RFC 8291 Appendix A. Outgoing posts use a named `HttpClient` `push` (section 6.14).
- **VAPID JWT**: header `{"typ":"JWT","alg":"ES256"}`, claims `aud` = the endpoint's origin (scheme and host), `exp` = now + 12 h (push services reject more than 24 h), `sub` = the subject setting. The signed token is cached per origin until 1 h before `exp`. Header `Authorization: vapid t={jwt}, k={public key}`.
- **VAPID keys**: ECDSA P-256. Admin → Notifications → Web push has "Generate keys" (server side). The public key is stored as a setting; the private key is encrypted with `SecretPurposes.PushVapidPrivate` and never shown, exported, logged or sent to the browser. Nothing is in the repo or appsettings. Subject (`mailto:` or `https:`) is the setting `notify.push.vapid_subject`; when empty the site's public URL is used.
- **Key change**: the key fingerprint is stored with each subscription. After a regenerate, old subscriptions are marked stale, the admin page shows how many ("37 devices need to turn alerts on again"), and a signed-in user's page script compares `subscription.options.applicationServerKey` with `/notifications/push/config` and re-subscribes silently if permission is still granted.
- **CSRF**: `subscribe`, `unsubscribe` and `test` are `fetch` posts from `pwa.js`/the page script; they send the antiforgery token in the `RequestVerificationToken` header (read from the form token the page already renders) and are `[ValidateAntiForgeryToken]` like every other signed-in post. The service worker's `pushsubscriptionchange` has no page and no token, so it does **not** call `subscribe`; it posts to `POST /notifications/push/renew` with `{oldEndpoint, subscription}`. `renew` is not cookie-authenticated (no antiforgery needed, cookies ignored): it is authorised by the old endpoint itself, a capability secret, matched by `endpoint_hash`; it replaces that row's endpoint and keys for the same user, and answers 404 with no detail when the old endpoint is unknown. Rate limit per address `notify.push.subscribe_per_hour`.
- **Subscribe endpoint** validates: `https`, port 443, host is not an IP literal and ends with an entry of `notify.push.allowed_hosts` (default `fcm.googleapis.com`, `updates.push.services.mozilla.com`, `push.apple.com`, `notify.windows.com`, subdomains allowed), endpoint length ≤ 2000, keys decode to the right sizes. Rate limit `RateKeys.For` with policy `notify-push` (`notify.push.subscribe_per_hour`, default 20). This blocks using the server to send requests to arbitrary hosts.
- **Payload** (encrypted, ≤ 3.5 KB): `{title, body, url, tag, lang, dir, icon, badge, ts}`. `tag` is the dedupe key so a repeat replaces the older banner. `url` is site-relative only. TTL header = `min(message expiry, notify.push.max_ttl_seconds)` (default 86400). Urgency `normal` (`notify.push.urgency`).
- **Service worker** handlers: `push` shows the notification (`registration.showNotification`); a push with no payload shows the generic text. `notificationclick` focuses a window already on that URL, else opens it. `pushsubscriptionchange` posts the new subscription and the old endpoint to `/notifications/push/renew` (see CSRF above).
- **Test**: "Send a test" posts a real push to the user's devices through the normal path, one per minute per user.
- **Device count (for S9 Home)**: `PushSubscriptionStore.CountForUserAsync(long userId, CancellationToken ct = default)` returns `Task<int>`, the number of the user's `push_subscription` rows whose `key_fingerprint` matches the current VAPID key (stale rows after a key change do not count, so Home asks again). One indexed `COUNT(*)` on `ix_push_user`. S9's push prompt shows only when it is 0. Part of S6-4.

### 6.9 PWA (G1)

`Features/Pwa/PwaController` (all `[AllowAnonymous]`, so the site wall never blocks installs):

| Route | Notes |
|---|---|
| `GET /site.webmanifest` | Stays in `BrandController` (`Features/SitePages/Controllers/BrandController.cs`, already `[AllowAnonymous]`); S6-3 extends it rather than moving it. The other two routes are in the new `PwaController`. Adds `id` (`/`), `lang` (default culture), `dir`, `description`, `categories` (`games`, `utilities`), `start_url` `/?source=pwa`, `shortcuts` (Gift codes, Schedule, Notifications; labels are localized resources; a shortcut is listed only when its route exists and its gate is not `Hidden` for everyone, so S6-3 can ship before S7-a and S6-2 and the list grows as they land), and separate icon entries: `any` (192, 512) and **`maskable`** (512, new). Cached 1 h. |
| `GET /sw.js` | Generated from a template with a config object (`cacheVersion` = content hash of the template and settings, `offlineUrl`, `networkTimeoutMs`). Headers `Content-Type: text/javascript`, `Cache-Control: no-cache`, `Service-Worker-Allowed: /`. |
| `GET /offline` | Static localized page. |

New files: `wwwroot/img/k/icon-maskable-512.png` (the mark with 20% safe-zone padding on the Night ground; a build-time generated asset checked in), `wwwroot/js/k/pwa.js`, `Features/Pwa/Views/Pwa/Offline.cshtml`, `Features/Pwa/sw.template.js` (embedded resource).

Caching strategy in the service worker:

| Request | Strategy |
|---|---|
| Navigation (HTML) | Network only, with the cached `/offline` shown **only when the fetch fails** (no network). There is no timeout by default (`pwa.network_timeout_ms` = 0): on a slow but working connection the page keeps loading instead of being replaced by "You're offline". The owner may set a timeout (for example 15000) if users report hangs. **HTML is never stored**, so a shared phone never shows another person's page. |
| `/css`, `/js`, `/fonts`, `/img` with `?v=` | Cache first (they are immutable by URL), cache name = `static-{cacheVersion}`, at most `pwa.max_static_entries` (default 120). |
| `/img/k/*` icons and `/offline` | Precached on install. |
| API and `POST`, `/admin`, `/account`, `/notifications`, `/me`, `/sw.js` | Network only, never cached. |
| Cross-origin images (MightPulse CDN) | Network only. |

Admin switch `pwa.enabled` (default on): when off, `/sw.js` serves a worker that unregisters itself and clears caches, and the manifest link is omitted. `RequestLog` marks `/sw.js` as static.

Install prompt: `pwa.js` stores the `beforeinstallprompt` event and shows "Install app" on the Notifications page and in the footer links (only when available). It never shows a banner on its own.

### 6.10 Calendar service

```csharp
public interface ICalendarService
{
    Task<string> BuildItemAsync(ScheduleItem item, string culture, CancellationToken ct);       // single-event .ics
    Task<string?> BuildFeedAsync(string token, CancellationToken ct);                           // null = unknown or revoked
    Task<FeedInfo> CreateFeedAsync(long userId, FeedOptions o, CancellationToken ct);           // revokes previous
    Task RevokeAsync(long userId, CancellationToken ct);
}
```

Format (`IcsWriter`, RFC 5545): `BEGIN:VCALENDAR`, `VERSION:2.0`, `PRODID:-//{host}//Schedule//EN`, `CALSCALE:GREGORIAN`, `METHOD:PUBLISH`, `X-WR-CALNAME` (localized site name plus "schedule"), `REFRESH-INTERVAL;VALUE=DURATION:PT{n}M` and `X-PUBLISHED-TTL` from `calendar.feed.refresh_minutes` (default 60). Each item is a `VEVENT`: `UID:{ScheduleItem.Key}@{host}` (stable, so updates replace), `DTSTAMP` now, `DTSTART:{yyyyMMddTHHmmssZ}` in UTC, `DTEND` from `EndsUtc` or start plus S2's `schedule.default_duration_minutes` (60, the same rule the schedule uses for state), `SUMMARY` (localized title), `DESCRIPTION` (type, link, "Sign up: {url}" when open, the user's own slot "Team B, row 3" in the feed), `URL`, `CATEGORIES`, `STATUS` (`CONFIRMED`, `TENTATIVE` for `Predicted`, `CANCELLED` for cancelled items, which are kept for `calendar.feed.cancelled_keep_hours` = 24 so clients remove them), optional `VALARM` (`TRIGGER:-PT{n}M`, `ACTION:DISPLAY`). All times UTC, so no `VTIMEZONE` is needed. Lines are folded at 75 octets with CRLF; text is escaped (`\\`, `\;`, `\,`, newline as `\n`); non-ASCII is UTF-8. Window: from now minus 1 day to now plus `calendar.feed.days_ahead` (45); at most `calendar.feed.max_items` (500) events. Items come from `IScheduleService.GetAsync(new ScheduleQuery(...)).Items` (S2; `Partial` is logged) filtered by the feed kinds, plus the user's sign-ups and lineups.

HTTP: strong `ETag` (hash of the body), `Cache-Control: private, max-age=900` (`calendar.feed.cache_seconds`), `304` when `If-None-Match` matches. Unknown or revoked token: `404` with `Cache-Control: no-store`, same body for both (no oracle). Rate limit: policy `calendar-feed` keyed **by token only** (`calendar.feed.per_hour`, default 60 per token). Not by address: Google, Apple and Outlook fetch every subscriber's feed from a few shared addresses, so an address limit would cut off all their users at once. Guessing is stopped separately: requests whose token is unknown or revoked count against the address (`calendar.feed.bad_token_per_hour`, default 30), and past that the address gets `429` for unknown tokens only. A 256-bit token cannot be guessed anyway; the limit just keeps the noise out of the logs. `last_used_utc` is updated at most once per 10 minutes.

**Token safety**: the token is the only credential. It is generated from `RandomNumberGenerator` (256 bits), looked up by SHA-256 hash (a fast hash is right for a random token), and stored encrypted (`SecretPurposes.CalendarFeedToken`) only so the page can show the link again. Every place that records a request path redacts it through one shared `SensitivePaths.Redact(path)` (section 6.14): request log, error log, deadline warnings, and the OpenTelemetry span. It is never put in a query string, a referrer-bearing link, or the audit log. "Add to Google Calendar" hands the URL to Google by design (Google fetches the feed); the card says so. The reverse proxy's own access log is the owner's to configure (note in the admin help text).

### 6.11 Copy-for-chat services

```csharp
public interface IChatShareSource                 // one per kind, in the feature that owns the data
{
    string Kind { get; }
    string FeatureKey { get; }                    // gate for the source data
    Task<ChatDoc?> BuildAsync(string key, ChatContext ctx, CancellationToken ct);
}
public sealed record ChatDoc(string Title, IReadOnlyList<ChatBlock> Blocks, string Url, DateTime? EventUtc);
public sealed record ChatBlock(ChatBlockKind Kind, string? Heading, IReadOnlyList<string> Lines);  // Text | List | Code | TimeLine
public interface IChatFormatter { string Render(ChatDoc doc, ChatFormat format, ChatContext ctx); }
```

`ChatContext` has culture, time zones for time lines (`share.chat.time_zones` plus the user's from `MeContext`), and the user's `IPlayerPrivacy`. Sources that list players are marked `[ListsPlayers(PrivacySurface.Export)]` (S1) and take `IPlayerPrivacy`, so the architecture test in S1 covers them. The endpoint is `GET /share/chat/{kind}/{key}` with policy `share-chat` (`share.chat.per_minute`, default 30 per `RateKeys`). It makes **no MightPulse call**: it only reads stored data (`StoredOnly` scope).

### 6.12 Background jobs summary

| Job | Schedule | Leader only | Setting for tick |
|---|---|---|---|
| `NotificationFanoutJob` | 5 s | yes | `notify.fanout.tick_seconds` |
| `NotificationDeliveryJob` | 5 s | yes | `notify.delivery.tick_seconds` |
| `ReminderDispatchJob` | 60 s | yes | `notify.reminder.tick_seconds` |
| `GiftCodeExpiryReminderJob` | 10 min | yes | `notify.code_expiring.tick_minutes`; raises `GiftCodeExpiringSoon` once per code and lead (`notify.code_expiring.lead_hours`, default `6`), from `gift_codes.expires_utc` |
| `NotificationRetentionJob` | 60 min | yes | `notify.retention.tick_minutes` |

All follow the pattern of `EventScheduleJob` (`DbLane.RunInBackgroundAsync`, `IJobLeadership`, failures logged, `JobStatus` row for the admin Jobs page). None pauses itself. Each has an owner on/off setting `notify.jobs.<name>.enabled` (default on); the master switch `notify.enabled` (default on) stops fan-out and delivery but keeps writing messages, so switching it on later does not lose the in-app history.

### 6.13 New domain events (summary)

| Event | Raised by | Handled by |
|---|---|---|
| `GiftCodeExpiringSoon(CodeId, Code, ExpiresUtc, LeadHours, OccurredUtc)` | `GiftCodeExpiryReminderJob` | S6 |
| `ClaimDecided(ClaimId, UserId, GovernorId, Approved, OccurredUtc)` | `GovernorClaimStore.ApproveAsync/RejectAsync` (after commit) | S6 |
| `NotificationDeliveryFailed(TargetId, Error, OccurredUtc)` | delivery job on a permanent target error | S8 queue (optional) |

Raised by siblings and handled here: S4 `TargetAlertRaised`; S7 `SignupPromoted`, `SignupWaitlisted`, `GiftCodeAutoClaimed`; S1 `GovernorVerified`, `GovernorLinked`, `GovernorUnlinked`, `PlayerOptedOut`; S2 `ScheduleItemStartingSoon`, `EventRescheduled`, `KvkDayEnded`; S3 `ChangelogEntryPublished`; S5 `KvkRanksCaptured`. (`GiftCodeRedeemed` from an earlier draft is dropped: S7's `GiftCodeAutoClaimed` is the one receipt event.)

### 6.14 Keeping secrets out of logs and traces

Four kinds of secret travel in URLs here: the calendar token (incoming path), the Discord webhook token (outgoing path), push endpoints (outgoing URL, a capability) and, later, bot tokens. Today several places would store them in clear (section 2). S6-1 adds the guard once, and each later PR registers its pattern:

- `Diagnostics/SensitivePaths.cs`: a small list of compiled patterns with timeouts, like `Redact` (`/me/calendar/[^/]+` to `/me/calendar/***.ics`; `/api/(v\d+/)?webhooks/(\d+)/[^/?\s]+` to `/api/webhooks/$2/***`; any URL whose host is on `notify.push.allowed_hosts` to `https://{host}/***`). `Redact.Text` calls it, so `app_log` (`DbLoggerProvider`), `error_log` (`ErrorLog`), job errors (`JobStatus`) are covered; `RequestLog` and `ErrorLog` run the stored path through it; `RequestDeadline` logs the redacted path.
- Named `HttpClient`s `push` and `discord` are registered with `RemoveAllLoggers()` (no "Start processing HTTP request {uri}" lines) and `AllowAutoRedirect = false`, timeout `notify.http.timeout_seconds`. They log their own line with the target **id** (subscription id or target id), never the URL.
- OpenTelemetry (`Diagnostics/Telemetry.cs`): `AddHttpClientInstrumentation` gets a filter that drops spans for the `push` and `discord` clients' hosts, and `AddAspNetCoreInstrumentation` an enrich step that rewrites `url.path`/`http.route` for `/me/calendar/` through `SensitivePaths`.
- Exceptions from the channels are wrapped so `ex.Message` never contains the URL (`HttpRequestException` messages can include it).
- A test feeds each pattern through every sink (request log row, error log row, `app_log` line, span) and asserts the secret part is gone.

---

## 7. MightPulse usage and quota

**None.** This spec adds no MightPulse call. All data is read from stored copies and our own tables. Push, Discord and calendar delivery use other services (browser push services, Discord) and are not part of the MightPulse quota planner (S2). The planner's "Me freshness" and schedule lines are not affected. Copy-for-chat and the calendar feed run inside `StoredOnly` and a test asserts no `IMightPulseClient` call (using the S2 architecture test that fails on unregistered callers).

External calls this spec adds (outside the quota planner, each with its own admin limit):

| Service | Endpoint | Frequency | Daily cost estimate | Limit |
|---|---|---|---|---|
| Browser push services | `POST` to each subscription endpoint | once per delivered push | users × messages; about 5,000 devices × 6 pushes = 30,000 | `notify.cap.push.per_user_per_day`, `notify.delivery.batch` |
| Discord webhook | `POST https://discord.com/api/webhooks/{id}/{token}` | once per target message; one `GET` on save | 20 targets × 15 posts = 300 | `notify.target.max_per_minute`, honours 429 `Retry-After` |

---

## 8. Admin settings

All keys register through the S2 `ISettings` catalog (`SettingDef`, group "Notifications" unless noted), each with English and Arabic label and help. Secrets use `Sensitive = true` and `SecretProtector`. No default is a secret.

### 8.1 Admin pages

New admin category **Notifications** (S8 §4.1 creates the category; each page below is a section with its own nav id and `Admin.Tab.*` label, added by the S6 PR that builds it):

1. **Channels** (`notifications`, `/admin/notifications`, S6-1): one card per registered channel (In-app, Web push, Discord webhook; later Discord bot, Telegram bot, Email) with an on/off switch, status ("ready", "needs keys"), 24-hour counts (sent, failed, skipped), and last error.
2. **Web push** (`notifypush`, `/admin/notifications/push`, S6-4): public key (copy), "Generate keys" (confirm text: "This turns off every device's alerts until they reopen the site. Continue?"), subject, allowed hosts, counts (devices, stale devices), and a "Send test to me".
3. **Alert types** (`notifytypes`, `/admin/notifications/types`, S6-1): a table of every type: on/off master, default In app, default Push, batch seconds, dedupe minutes, TTL, daily cap, ignores quiet hours, allows targets. "Reset to default" per row.
4. **Templates** (`notifytemplates`, `/admin/notifications/templates`, S6-1): per type and language title and body overrides with a live preview (rendered with sample args) and a warning when one language is empty (matches overhaul §4.10).
5. **Alliance channels** (`notifytargets`, `/admin/notifications/targets`, S6-5): all targets (alliance, name, kind, enabled, last result), with "Send test", "Disable" and "Delete", and "Add for site" (owner-run channel with scope `site`: gets every type). Secrets masked.
6. **Send log** (`notifylog`, `/admin/notifications/log`, S6-1): filter by type, channel, status, user, last 14 days; columns time, type, channel, recipient (user id or target name), status, reason, attempts. Export CSV of the filtered rows without secrets.
7. **Calendar feeds** (`notifycalendar`, `/admin/notifications/calendar`, S6-7): counts and a "Revoke all feeds" button (confirm).

### 8.2 Settings table

| Key | Admin page | Type | Default | Meaning |
|---|---|---|---|---|
| `notify.enabled` | Channels | bool | on | Master switch for fan-out and delivery. |
| `notify.channel.inapp.enabled` | Channels | bool | on | In-app inbox. |
| `notify.channel.push.enabled` | Channels | bool | off until keys exist | Web push. Cannot be turned on without VAPID keys. |
| `notify.channel.discord_webhook.enabled` | Channels | bool | on | Discord webhooks. Q3 adds `notify.channel.discord_bot.enabled` and `notify.channel.telegram_bot.enabled` the same way. |
| `notify.jobs.<fanout|delivery|reminder|code_expiring|retention>.enabled` | Channels | bool | on | Each job. |
| `notify.fanout.tick_seconds`, `notify.delivery.tick_seconds` | Channels | int 1..60 | 5 | Job ticks. |
| `notify.fanout.batch` | Channels | int 1..200 | 20 | Messages per fan-out tick. |
| `notify.fanout.page_size` | Channels | int 50..5000 | 500 | Users per query page. |
| `notify.delivery.batch` | Channels | int 10..2000 | 200 | Deliveries per tick. |
| `notify.holder_cache_seconds` | Channels | int 0..600 | 60 | Cache for governor to account lookup (receipts). |
| `notify.fanout.inapp_active_days` | Channels | int 0..365 | 45 | Broadcast in-app rows only for users seen this recently (0 = everyone). Personal types ignore it. |
| `notify.giftcode.reconcile_minutes` | Alert types | int 0..1440 | 60 | Sweep for active codes with no "new code" message (lost events); 0 = off. |
| `notify.http.timeout_seconds` | Channels | int 2..60 | 10 | Timeout for push and Discord posts. |
| `notify.jobs.*` ticks: `notify.reminder.tick_seconds`, `notify.code_expiring.tick_minutes`, `notify.retention.tick_minutes` | Channels | int | 60 s, 10 min, 60 min | Job intervals. |
| `notify.reminder.retention_days` | Channels | int 1..30 | 2 | Sent or past reminders kept. |
| `notify.calendar.stale_seconds` | Calendar | int 0..86400 | 3600 | Serve the last good feed copy from memory this long when the schedule read fails. |
| `notify.target.kind_order` | Channels | text list | discord_bot,discord_webhook | Which target in one Discord channel posts first (6.5). |
| `notify.target.group_by_channel` | Channels | bool | on | One post per Discord channel; off = every target posts. |
| `notify.push.vapid_public_key` | Web push | text | empty | Generated in admin. |
| `notify.push.vapid_private_key_protected` | Web push | secret | empty | Encrypted with the master key. Never exported. |
| `notify.push.vapid_subject` | Web push | text | empty (site URL) | `mailto:` or `https:` contact for push services. |
| `notify.push.allowed_hosts` | Web push | text list | the four push-service suffixes | Hosts an endpoint may use. |
| `notify.push.max_per_user` | Web push | int 1..20 | 5 | Devices per account. |
| `notify.push.subscribe_per_hour` | Limits | int 1..200 | 20 | Subscribe calls per user and address. |
| `notify.push.max_ttl_seconds` | Web push | int 60..2592000 | 86400 | Longest a push may wait at the push service. |
| `notify.push.urgency` | Web push | enum | normal | `very-low`, `low`, `normal`, `high`. |
| `notify.push.max_body` | Web push | int 40..400 | 140 | Body length. |
| `notify.push.hide_details_default` | Web push | bool | off | Default for the lock-screen privacy switch. |
| `notify.quiet.default_start`, `notify.quiet.default_end` | Alert types | TimeOfDay | 23:00, 07:00 | Shown when a user turns quiet hours on. |
| `notify.type.<key>.enabled` | Alert types | bool | on | Master per type. |
| `notify.type.<key>.default.inapp` / `.push` | Alert types | bool | table in 6.1 | Default per channel. |
| `notify.type.<key>.batch_seconds` | Alert types | int 0..3600 | table in 6.1 | Merge window. |
| `notify.type.<key>.dedupe_minutes` | Alert types | int 0..10080 | table in 6.1 | 0 = never repeat for the same key. |
| `notify.type.<key>.ttl_hours` | Alert types | int 1..720 | table in 6.1 | Message lifetime when the source gives none. |
| `notify.type.<key>.ignores_quiet` | Alert types | bool | off | Bypasses quiet hours. |
| `notify.type.<key>.allows_targets` | Alert types | bool | table in 6.1 | Alliance channels may receive it. |
| `notify.type.<key>.priority` | Alert types | int 0..9 | 5 | Delivery order. |
| `notify.cap.push.per_user_per_day` | Limits | int 0..500 | 20 | 0 = no cap. |
| `notify.batch.max_items` | Alert types | int 1..20 | 5 | Items listed in a merged message. |
| `notify.retry.max_attempts` | Channels | int 1..10 | 4 | |
| `notify.retry.delays_minutes` | Channels | int list | 1,5,30 | |
| `notify.target.max_per_minute` | Limits | int 1..120 | 20 | Posts per target per minute. |
| `notify.target.max_per_alliance` | Limits | int 1..20 | 3 | Targets one alliance may add. |
| `notify.discord.allowed_hosts` | Channels | text list | `discord.com`, `discordapp.com`, `ptb.discord.com`, `canary.discord.com` | Webhook URL hosts. |
| `notify.discord.embed_colour` | Channels | colour | the Night theme's `--k-accent` hex | Embed stripe. |
| `notify.health.target_failures` | Channels | int 1..50 | 5 | Failures before a target shows in "Needs you". |
| `notify.giftcode.suppress_when_auto_claim` | Alert types | bool | on | No "new code" alert for users whose codes are auto-claimed. |
| `notify.receipts.include_already` | Alert types | bool | off | Receipt for "already claimed". |
| `notify.event_new.include_rule_created` | Alert types | bool | off | Alert for events made by a repeat rule. |
| `notify.dedupe.bear_results_minutes` | Alert types | int | 120 | |
| `notify.code_expiring.lead_hours` | Alert types | int list | 6 | When to remind before a code expires. |
| `notify.reminder.lead_choices` | Alert types | int list | 5,15,30,60 | Choices on "Remind me". |
| `notify.reminder.grace_minutes` | Alert types | int 0..60 | 5 | A reminder due this long ago still goes out. |
| `notify.reminder.max_per_user` | Limits | int 1..500 | 50 | |
| `notify.reminder.dedupe_minutes` | Alert types | int 0..120 | 15 | |
| `notify.inbox.page_size` | Channels | int 5..100 | 20 | |
| `notify.inbox.retention_days` | Channels | int 1..365 | 30 | |
| `notify.inbox.count_cache_seconds` | Channels | int 0..300 | 30 | |
| `notify.log.retention_days` | Channels | int 1..90 | 14 | |
| `notify.retention.batch_size` | Channels | int 100..10000 | 1000 | |
| `pwa.enabled` | Channels | bool | on | Manifest link and service worker. |
| `pwa.network_timeout_ms` | Channels | int 0..30000 | 0 | 0 = show the offline page only when there is no network; above 0 = also after this wait. |
| `pwa.max_static_entries` | Channels | int 20..500 | 120 | |
| `calendar.feed.enabled` | Calendar | bool | on | Feed and per-item `.ics`. |
| `calendar.feed.days_ahead` | Calendar | int 1..365 | 45 | |
| `calendar.feed.max_items` | Calendar | int 10..2000 | 500 | |
| `calendar.feed.refresh_minutes` | Calendar | int 15..1440 | 60 | Hint for clients. |
| `calendar.feed.cache_seconds` | Calendar | int 0..3600 | 900 | |
| `calendar.feed.per_hour` | Limits | int 1..600 | 60 | Fetches per feed token (never per address). |
| `calendar.feed.bad_token_per_hour` | Limits | int 1..600 | 30 | Unknown or revoked token fetches per address before 429. |
| `calendar.feed.default_alarm_minutes` | Calendar | int 0..1440 | 15 | 0 = none. |
| `calendar.feed.alarm_choices` | Calendar | int list | 0,5,15,30,60 | |
| `calendar.feed.cancelled_keep_hours` | Calendar | int 0..168 | 24 | |
| `calendar.feed.revoked_retention_days` | Calendar | int 0..90 | 7 | |
| `share.chat.enabled` | Channels | bool | on | Copy for chat. |
| `share.chat.formats` | Channels | text list | whatsapp,line,kakao,plain,discord | Formats offered. |
| `share.chat.time_zones` | Channels | text list | UTC | Extra zones in time lines (the sender's zone is added). |
| `share.chat.max_length.<format>` | Channels | int | 3500 | |
| `share.chat.max_url_length` | Channels | int | 1800 | Longest encoded text for "Open WhatsApp/LINE". |
| `share.chat.per_minute` | Limits | int | 30 | |
| `share.chat.discord_suppress_embed` | Channels | bool | on | `<url>` form. |
| Template overrides | Templates | text per type and language | empty | Replace default text. |
| Feature audiences | Members → Feature access | grammar | see section 9 | `notifications.manage`, `notifications.push`, `notifications.alliance-channels`, `schedule.feed`, `share.chat`. |

---

## 9. Access and privacy

| Feature key | Default audience | Previewable | Notes |
|---|---|---|---|
| `notifications.manage` | signed-in (S1) | no | Inbox and settings. |
| `notifications.push` | signed-in | no | Subscribe a device. Can be given to a plan later (S1 grammar `signed-in|plan:x`). |
| `notifications.alliance-channels` | officer | no | Add and edit webhooks for one's own alliance. Owner can do all. |
| `schedule.feed` | signed-in (S1) | no | Personal feed. |
| `share.chat` | everyone | no | Anonymous visitors can copy kinds whose source feature is `everyone` (codes, schedule). |

Privacy rules:

- **Sensitive data never in messages** (D5). A test renders every type with a fixture and fails if the output contains a governor ID pattern, an email, the words in the shield/burn resource keys, or a location pair.
- **Opt-out (M3)**: `IPlayerPrivacy` surfaces `Notification` and `Export` are always "drop". Target-moved, lineup and bear results skip opted-out players; the fan-out stage re-checks at send time, and `PlayerOptedOut` cancels queued deliveries (`CancelOnPlayerOptedOut` deletes rows by `subject_governor_id`, including the recipient's own derived messages). Lineup chat text drops opted-out names. Alliance posts never contain player names.
- **Credentials**: webhook URLs and push endpoints and keys are encrypted at rest, masked in UI, excluded from backup export, and never logged or traced (section 6.14 lists every sink and how it is guarded). Calendar tokens are stored hashed (and protected for re-display), redacted in request logs, and revocable.
- **SSRF**: the server only posts to Discord hosts and push-service hosts on the allow lists, over `https`, no redirects followed, 10 s timeout (`notify.http.timeout_seconds`, default 10).
- **Abuse**: webhook creation is limited per alliance and per user; Discord mentions are always suppressed except one explicit role id; an officer who loses the officer role can no longer edit targets, and the owner can disable any target.
- **Lock screen**: the "hide details" switch.
- **Unsubscribe**: every push can be turned off from the device and the Notifications page; deleting an account deletes its subscriptions, preferences, reminders and feed.
- **Preview (signed-out)**: no notification routes are previewable. The offline page, manifest, `sw.js` and per-item `.ics` are anonymous. The share-chat endpoint serves only everyone-level kinds to visitors.

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| Push service answers 404 or 410 | Delete the subscription; the page shows one fewer device. |
| Push 429 or 5xx | Retry with backoff; honours `Retry-After`. |
| All of a user's devices fail | Delivery `failed`; the in-app copy is still there. |
| User has no push device | Push delivery `skipped(no_device)`. In-app still arrives. |
| Permission revoked in browser | Next push 404/410 or the page script notices `Notification.permission='denied'` and calls unsubscribe. |
| VAPID keys regenerated | Old subscriptions marked stale; silent re-subscribe on next visit; admin sees the count. |
| Discord webhook deleted (404) | Delivery `failed(permanent)` with "webhook not found"; target stays enabled and shown red with its error; appears in S8's "Needs you". |
| Discord 429 | Wait `Retry-After`, then retry; other targets are not blocked. |
| Discord 5xx or network | Retry per delays. |
| Same message to two targets in the same Discord channel | One post: the second target is tried only after the first fails (6.5). |
| Gift code published twice (a source re-finds it) | Unique `(type_key, dedupe_key)` makes the second a no-op. |
| Lineup re-published | Silent inside 30 minutes; after that a new message. |
| Event rescheduled after reminders sent | `EventRescheduled` notifies signed-up users; unsent explicit reminders move; a sent one is not re-sent. |
| Event cancelled | Unsent reminders are cleared at dispatch (item missing or cancelled); the feed keeps `STATUS:CANCELLED` for 24 h. |
| Item list from S2 is empty or fails | The feed returns the sign-ups part only and a `X-Partial` comment line is not added; the failure is logged. Never a 500 for a calendar client (returns last good ETag copy for `notify.calendar.stale_seconds`, default 3600, from memory). |
| User changes time zone | Quiet hours use the stored zone at send time; a change takes effect for the next tick. |
| Invalid or unknown time zone id | Fall back to `me.default_time_zone`; log once. |
| DST change | `TimeZoneInfo` conversion; a window that does not exist on that day starts at the next valid minute. |
| Quiet window ends while the message is expired | Dropped as `skipped(expired)`, never sent late. |
| Banned user | Excluded at fan-out; existing subscriptions are skipped. |
| Governor link moves to another account (claim) | `ClaimDecided` fires; the loser's receipts stop at the next lookup (cache 60 s); queued deliveries about that governor for the old account are cancelled by `GovernorUnlinked`. |
| Alliance renamed or moved kingdom | Targets are keyed by `aid`; `kid` and `tag` are refreshed when an officer opens the page and by the owner. Kingdom-scoped types for a target use the stored `kid`. |
| Webhook for an alliance whose officer left | Stays active; the owner or a new officer can edit. |
| Offline when pressing "Send a test" | Button shows "You're offline." |
| Service worker upgrade | Old caches deleted at activate; open pages keep their URLs. |
| `pwa.enabled` turned off | The old worker unregisters itself on its next update check. |
| Database slow or down | Handlers fail and are logged by the publisher (existing behaviour); the domain action still succeeds; jobs retry on the next tick. A lost message is acceptable only for the failing event; the code remains on the public list. |
| Two nodes | Jobs are leader-only; `INSERT IGNORE` and unique keys make a double run harmless. |
| Very large fan-out | Paged user query, batched inserts of 1000 rows, so memory and lock time stay small. |
| Arabic template missing | Falls back to English and shows a warning on the Templates page; the resource-key test fails the build for built-in text. |
| Unread count after sign-out on a shared device | Inbox is per user; no inbox data is cached on the device; push `url` goes through normal auth. |

---

## 11. Acceptance checks and test plan

### Acceptance checks

- Every `IDomainEvent` type in the assembly is in the handled table or the ignore list (architecture test); `EventStartingSoon`, `LineupPublished`, `EventScheduled`, `BearHuntResultsSaved`, `RemovalRequested` each produce a message in tests.
- A gift code published creates exactly one message and one delivery per opted-in user and channel; a second publish of the same code creates none.
- With `notify.giftcode.suppress_when_auto_claim` on, a user with active auto-redeem gets the receipt but not "new code".
- Three codes published within the batch window produce one merged push per user.
- Quiet hours 23:00 to 07:00 in `Africa/Cairo`: a push due at 02:00 local is deferred to 07:00 local, and dropped if it expired before then. In-app is delivered at once.
- A lineup publish tells each placed member their team and row, tells signed-up unplaced members they are not placed, posts a link-only message to targets, and contains no player name.
- Opted-out players get no `target.alert` and are dropped from chat lineups; `PlayerOptedOut` cancels queued deliveries.
- A push endpoint returning 410 deletes the subscription.
- Subscribe rejects an endpoint on a host outside the allow list and a non-https endpoint.
- VAPID private key is never in any response, log line, export or `appsettings`.
- The Discord save rejects a non-allowed host and a URL that Discord does not accept; the stored URL cannot be read back from any page.
- `allowed_mentions.parse` is always empty.
- After a Discord post, a push send and a calendar fetch, no row of `app_log`, `error_log`, `request_log` and no exported span contains the webhook token, the push endpoint path or the calendar token (6.14).
- 200 calendar fetches for 200 different tokens from one address all succeed; the 31st unknown-token fetch from one address in an hour gets 429.
- The service worker's `pushsubscriptionchange` renews a subscription through `/notifications/push/renew` without an antiforgery token; `subscribe` without the token is refused.
- A user holding two governors gets two auto-claim receipts for one code (one per governor), not one.
- On a throttled connection (page takes 8 s), a navigation shows the page, not `/offline`, with default settings.
- The calendar feed: valid token returns a parseable `.ics` (RFC 5545 line folding, escaping, UTC times); revoked or unknown token returns the same 404; regenerate invalidates the old URL; `If-None-Match` returns 304; the token never appears in `request_log`.
- `.ics` for one item has a stable `UID`, correct `DTSTART`, and a `VALARM` when asked.
- Copy for chat gives, for each format, text without markdown characters for LINE and Kakao, with `*bold*` for WhatsApp, `**bold**` for Discord, and includes UTC plus the sender's zone.
- Offline: with the network off, a navigation shows `/offline`; static assets of visited pages still load; no HTML page is stored.
- `/site.webmanifest` validates (maskable icon present, shortcuts resolve, `id`, `lang`, `dir`); `/sw.js` is `no-cache`; the manifest and `sw.js` are reachable when `RequireSignIn` is on.
- All new text exists in English and Arabic; the Notifications page, inbox and Discord posts render correctly RTL.
- Every setting in section 8 is in the catalog with a label and help, default inside range, and none holds a secret default.

### Test plan

- **Unit:** `NotificationCatalog` completeness; quiet-hours math (wrap over midnight, DST, equal start and end, bad zone); batching merge; cap; dedupe key builders; `IcsWriter` (folding at 75 octets, escaping, UTC); `ChatFormatter` per format including RTL marker and truncation; Discord URL validator; push endpoint validator; renderer fallbacks; same-channel grouping and kind order; template placeholder handling; token generation and hash.
- **Integration (MySQL test schema):** handler to message to fan-out to delivery with fake channels; unique-key idempotence; opt-out cancel; `ReminderDispatchJob` with a moved item; retention job; migrations apply on a copy of `kingshot_test`; calendar controller 304 and 404; push subscribe and unsubscribe with a fake `IWebPushSender`; Discord channel against a local stub server (429, 404, 500).
- **Architecture:** all handled events; `INotificationChannel` implementations registered; no `HttpClient` use outside the two channel classes and the ICS-free controllers; classes marked `[ListsPlayers]` take `IPlayerPrivacy`; no `IMightPulseClient` in `Features/Notifications`, `Calendar`, `Pwa`, `ShareChat`.
- **Journeys (Playwright):** sign in, open Notifications, toggle a type, save quiet hours; subscribe with a mocked push permission; offline page with network blocked; copy-for-chat sheet copies the expected text (clipboard read in the test); create, copy and revoke the calendar link; officer adds a webhook against a stub; Arabic RTL screenshot of the settings and inbox.
- **Manual before release:** a real phone (Android Chrome and iOS Home Screen) receives a real push; a real Discord channel receives a test; a real Google Calendar and Apple Calendar subscribe to the feed.

---

## 12. Delivery: ordered PRs (one per feature, stacked where migrations chain)

| # | PR | Size | Depends on | Migration |
|---|---|---|---|---|
| 1 | **Notifier core**: catalog, `notification_message`/`delivery`/`pref`/`user_settings`/`template`, `INotifier`, fan-out and delivery jobs, in-app channel, renderer, retention job, `SensitivePaths` and the log/trace guard (6.14), settings registration, admin Channels and Alert types, the handled and ignored event lists with the architecture test (every existing event starts on the ignore list with a "moves in S6-1b" note), one handler end to end (`NotifyOnGiftCodePublished` plus the reconcile sweep) so the pipeline is proven. Ships with push and Discord off. | L | S1-2 (Me context), S2-1 (settings catalog) | `0064_notifications_core` |
| 1b | **Handlers for existing events**: `NotifyOnEventStartingSoon`, `NotifyOnEventScheduled` (with the new `FromRule` flag), `NotifyOnLineupPublished`, `NotifyOnBearHuntResults`, `NotifyOnRemovalRequested`; new events `ClaimDecided` and `GiftCodeExpiringSoon` with their raise points and `GiftCodeExpiryReminderJob`; admin Templates and Send log. Moves those rows from the ignore list to the handled list. Split from PR 1 so the infrastructure and the per-event behaviour are reviewed apart (PR 1 alone is already L). | M | 1 | none |
| 2 | **Notifications page and inbox**: `/notifications` inbox and settings, quiet hours, scope, unread count in the shell, avatar-menu link wiring with S3. | M | 1, S3 menu PR | none (uses 1) |
| 3 | **PWA** (G1): manifest changes, `sw.js`, offline page, maskable icon, `pwa.js`, admin switch, layout line, anonymous routes. | M | none | none |
| 4 | **Web push** (G2): in-house `WebPushCrypto` (RFC 8291/8292, tested on the RFC vectors), VAPID keys admin, `push_subscription`, subscribe/renew endpoints, push channel, service worker push handlers, device UI, `PushSubscriptionStore.CountForUserAsync` (6.8, for S9 Home), tests with fake sender. | L | 1, 2, 3 | `0074_push_subscription` |
| 5 | **Discord webhooks** (G3): `notify_target`, channel, officer page, admin alliance channels, same-channel grouping (`external_channel_id`), health. | M | 1, S1 (officer gate) | `0079_notify_targets` |
| 6 | **Schedule alerts and reminders** (C2 reminders): handlers for `ScheduleItemStartingSoon`, `EventRescheduled`, `KvkDayEnded`, `KvkRanksCaptured`, `IReminderService`, `user_reminder`, `ReminderDispatchJob`. | M | 1, S2 PR 4 and 5 | `0085_user_reminder` |
| 7 | **Calendar** (C2): `IcsWriter`, per-item `.ics`, feed with tokens, card on settings, registers the calendar pattern in `SensitivePaths` (6.14), token-only rate limit. | M | 2, S2 PR 4 | `0087_calendar_feed` |
| 8 | **Copy for chat** (G7): formatter, endpoint, partial, `user_preference.chat_format`, sources for codes, schedule, lineup, bear results. | S | S2-4 for the schedule sources (codes, lineup and bear sources need nothing); S7 places the buttons | `0088_user_pref_chat_format` |
| 9 | **Code alerts and receipts** (F4 delivery): `NotifyOnGiftCodeAutoClaimed` (per-user coalescing), `CancelOnGovernorUnlinked`, auto-claim suppression, `S7` page links. | S | 1, 1b, 4, S7-i (raises `GiftCodeAutoClaimed`) | none |
| 10 | **Target alert notices**: `NotifyOnTargetAlertRaised` (type `target.alert`, text through `IChangeFeed.ByIdAsync`, push cap `targets.alerts_per_user_per_day`), moves `TargetAlertRaised` from the ignore list to the handled list. Added at the index pass: S4 split its alerts into S4-k, and the handler needed a PR that waits for it. | S | 1, S4-k (raises `TargetAlertRaised`) | none |

Order: 3 can start at once; 1, then 1b and 2 (in either order); 4 to 9 follow (9 needs 1b for the expiry job). Migrations chain 1, 4, 5, 6, 7, 8, so those stack. These are S6-1 to S6-10 in the global order of `2026-12-06-q1-index.md` (which also fixes the migration numbers); 1b is new in the 2026-12-06 review and has its index row right after S6-1 (no migration); 10 was added at the index pass. Each PR goes through the Codex review loop; none is merged by an agent.

---

## 13. Owner check

None. All design calls above are decisions; the owner can change any default from admin.

---

## Appendix: interfaces this spec expects from siblings

| From | Needs |
|---|---|
| S1 | `IMeAccessor` (`TimeZoneId`, `Kingdom.Kid`, `Alliance.Aid`, `IsOfficerOf`), `IPlayerPrivacy` + `PrivacySurface.Notification`/`Export`, `IAccessService.GateForAsync`, `RateKeys.For`, feature keys `notifications.manage`, `schedule.feed`, events `GovernorLinked`, `GovernorVerified`, `GovernorUnlinked`, `PlayerOptedOut`. |
| S2 | `IScheduleService` (`GetAsync` returning `ScheduleResult`, `FindAsync`), `ScheduleItem.Key/Kid/Aid`, `ISettings` catalog, `schedule.default_duration_minutes`, events `ScheduleItemStartingSoon`, `EventRescheduled`, `KvkDayEnded`. |
| S3 | Avatar menu row for Notifications, `ChangelogEntryPublished`. |
| S4 | Raise `TargetAlertRaised`; `IChangeFeed.ByIdAsync` for the alert text; register chat sources (`player-card`, `alliance-roster`, `kingdom-card`, `compare`). |
| S5 | `KvkRanksCaptured` (handled here, final only). |
| S7 | Place the Remind me (calls `IReminderService` through `POST /notifications/reminders`), Add to calendar (`GET /calendar/item.ics?key=`) and Copy for chat buttons; raise `SignupPromoted`, `SignupWaitlisted` and `GiftCodeAutoClaimed`; show receipts from its own `gift_code_redemptions` query. |
| S8 | Create the Notifications admin category (sections are added by S6 PRs); read `INotifyHealth.BrokenTargetsAsync`; handle `ClaimDecided` raise points in the claims flow it owns (this spec adds only the event raise). |
