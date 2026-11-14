# Pipeline revision: what gets built next, and in what order (2026-11-15)

This revises the build order in `2026-11-11-kingshot-utils-design.md` §8A and the foundation roadmap
(`docs/superpowers/plans/2026-11-14-foundation-roadmap.md`). Feature details stay in the main spec (§7.x); this
document records the order, the changes to those sections, and the rules every new feature follows.

## 1. Why

The alliance has not had a KvK yet. Today three things are coordinated by hand, and the owner rates them as equally
costly: **gift codes, Bear Hunt, and event sign-ups**. The pipeline therefore puts those first and moves the KvK tools
to when the kingdom's first KvK is close. Ideas from community projects (starred on GitHub) and from the owner's
remoteapps code bases were reviewed; the useful ones are placed below, the rest are dropped with a reason.

Success: members get codes without doing anything, sign up for events from a link, and the owner stops keeping
Bear Hunt results and sign-up lists in chat and spreadsheets.

## 2. Rules for every new feature (user decisions)

1. **Everything is configurable** (user, 2026-11-15). Each feature's on/off, access (through the existing Feature
   access panel), sources, schedules, limits, caps, slot lengths, deadlines, point values and member-facing text are
   set by the owner in admin, take effect without a restart or redeploy, and ship with sensible defaults. No game rule
   is hardcoded. Each plan lists every setting with its admin page and default.
2. **The owner manages everything for now** (user, 2026-11-15). Creating events, editing sign-up lists and entering
   Bear Hunt results is owner-only. The spec's "officer edit link" ideas (§7.14, §7.16) are **not built now**. Leave a
   seam: permissions are checked through one place (`AccessService` / roles stored as data, per the accounts design),
   so an Officer role the owner assigns in admin can be added later without touching each feature.
3. **The site's own translation files stay the only UI translation** (`SharedResource.resx`,
   `SharedResource.ar.resx`). The remoteapps database translation module is not used. Every new string is added in
   English and Arabic and works right-to-left.
4. Existing rules still hold: services hold the logic (bot-ready, §7.18), domain events for things a bot would
   announce, "not available" never shown as 0, no inline scripts (CSP), the official MightPulse API only (§7B).

## 3. Order

Each step is its own plan, branch and pull request, written when its turn comes, and leaves the site working.

### Step 1. UI fixes from the public UI inventory
From `inventory-kingshot-utils.md`, still open in the code on 2026-11-15:
- Error page: add links to Home and to the page that was requested.
- Name-search results: compact power (`Html.CompactNumber`) with the exact value in `title`.
- Home's "Site owner: choose it in the admin area" and the sign-in page's owner-password link: shown only to the owner
  (the break-glass URL `/admin/login` stays reachable directly).
- Pending auto-reload: after the 12-reload cap, replace the "refreshes by itself" sentence with a "taking longer than
  usual" message and a Reload button.
- Refresh limits shown as text at body contrast instead of a disabled button's label.
- A removal-request route for a tracked player (form with governor ID; requests land in admin for the owner to act on).

### Step 2. Gift codes (main spec §7.13, with these changes)
- **Codes list first, then auto-redeem**, as two pull requests.
- **Several sources, not one** (idea from SPB Alliance Hub). The owner adds, removes, enables and disables sources in
  admin and sets the check interval (default hourly). A source that blocks automated fetching is marked unavailable
  and skipped; the fetcher never bypasses blocking or captchas. Each run is logged: sources checked/failed, new,
  duplicate, expired.
- **New codes found by a source go to a review queue** in admin unless the owner turns on "publish automatically";
  hand-added codes publish at once. Default: publish automatically for sources the owner marks trusted.
- **Late registrations get active codes**: an ID registered later is redeemed against every code still active
  (idea from kingshot-explorer).
- Result categories as in §7.13 (success, already redeemed, invalid ID, failed) plus "rejected by the game" when the
  service refuses for another reason. Rate limit, retry count, retry delay and the auto-pause threshold for invalid
  IDs are admin settings (defaults: 30 per minute, 3 retries, 10 minutes, 3 invalid results).
- reCAPTCHA (pattern from remoteapps `RecaptchaValidator`) on the public ID-registration form, switchable in admin,
  off until the owner adds keys.
- The auto-redeem part stays isolated and best-effort: a broken game service never affects other pages.

### Step 3. Event sign-ups (main spec §7.17, generalized)
- One generic **event type** model the owner defines in admin: name (per language), whether it has teams and rows,
  slots, a sign-up deadline, and the questions asked (availability, troop type, and so on). Defaults seeded for
  Bear Hunt, Swordland Showdown and Tri-Alliance Clash; the owner can edit or add types.
- The owner creates an event from a type (date and time in UTC, shown in local time too) and shares one link.
  Members sign up with their governor ID (validated through MightPulse, fail-open if MightPulse is down) and can
  change or withdraw their entry from the same browser until the deadline.
- The owner sees the list, edits it, and for team events gets a suggested lineup (captains and rows balanced by
  power, as §7.17), adjusts it, and publishes it as a shareable page.
- reCAPTCHA as in step 2.

### Step 4. History
As already planned in `docs/superpowers/plans/2026-11-14-history.md` (migration `0021` or the next free number).

### Step 5. Bear Hunt tracker and damage calculator (main spec §7.14)
- The owner records each hunt; a hunt can start from that Bear Hunt event's sign-up list (step 3) or copy the previous
  roster.
- Results entered by hand or **imported from a CSV/Excel file** (column mapping chosen on import; the import is
  previewed before saving). The browser-side parsing pattern comes from remoteapps (papaparse / xlsx).
- Views as §7.14, with trends drawn from History.
- **Damage calculator** (idea from NXS guides): a public page estimating a hunt's damage from inputs the member
  enters. The formula's coefficients are admin settings, not code.
- Screenshots of results need file storage (step 6c); until storage is configured, the upload control is hidden.

### Step 6. Foundation pieces, each built just before the first feature that needs it
Unchanged in substance from the foundation roadmap, moved to "just in time":
- 6a. **Notifications** (installable web app, opt-in per topic, OneSignal web push): first user is "new gift code"
  and "event starts soon". Off until keys are added in admin.
- 6b. **Share cards** (SkiaSharp + HarfBuzz, Arabic shaped): for published lineups and player/alliance links.
- 6c. **File storage** (S3-compatible behind an interface): for Bear Hunt screenshots.
- 6d. **Live updates** (SignalR): needed by the KvK tools in step 7.
- QR codes for event and lineup links (from remoteapps `jquery-qrcode`) come with whichever step first shares a link
  for printing or another device; small enough to go with step 3.

### Step 7. KvK tools, when the kingdom's first KvK is close
The owner decides when this starts. In order:
1. **KvK prep guide** (idea from kingdom-1241 `/kvk/prep`): the prep week with a countdown per day and points per
   item per day. Days, items and points are admin data, not code.
2. **KvK buff scheduler** (main spec §7.16) with automatic slot assignment by points at each day's deadline, late
   sign-ups into free slots, and a draft the owner publishes (ideas from kingdom-1241 `/kvk/ministry`).
3. **Rally Sync** (kingdom-1241): rally leaders enter march times and every rally lands in the same second;
   counter-rally and garrison modes; needs step 6d.
4. **Battle plan and commander checklist** pages, each behind its own password set in admin (kingdom-1241).

### Step 8. Later
- AI advisor answering from the site's own data, using tool calls into existing services (pattern from remoteapps
  `FND_AI_Helper` `[CallableFunction]`; idea from kingdom846). Provider and key in admin.
- AI translation of owner-written text only (event descriptions, battle plans), with a game-term glossary, run when
  the text changes (idea from kingdom-1241). Not the UI strings.
- "This is me" personal card on Home, stored on the device (UI inventory).
- Merge planner (§7.12), kingdom map (§7.10), Discord bot (§7.18) as already specified.

## 3A. Decisions settled after the builder review (*Claude's calls*, following rule 1)
- **Who may take part** is an admin setting per feature: anyone with a valid governor ID, the home kingdom, or the
  home alliance(s). Defaults: gift-code registration open to anyone; event sign-ups limited to the home alliance
  (checked against the stored roster, fail-open when the roster is unavailable). Events belong to the one home
  alliance for now (main spec §7.18 assumes one alliance); no owning-alliance column yet. The redeem run size follows
  from the registered count and the admin rate limit; admin shows the estimated run time.
- **Accepting a removal request** adds the governor ID to a lasting removal list, deletes its stored copies, history
  snapshots, search-index rows and watchlist entries, and every writer (stored copies, snapshots, search index,
  watchlist) checks the list before saving. The player's page then shows "Removed at the player's request" instead
  of data. The owner can undo a removal in admin. Gift-code registration stays allowed, since the player registers
  themselves.
- **Notifications come after step 3.** Gift codes and sign-ups ship without push; they raise domain events
  (`GiftCodePublished`, `EventStartingSoon`) from the start, and step 6a adds push delivery for them without changing
  the producers.
- **Events can repeat.** An event type may carry an optional repeat rule (for example every 2 days at a set UTC time)
  that the owner sets in admin; the site creates the next instance ahead of time, each with its own sign-up link,
  plus one stable "next <event>" link that always opens the upcoming instance. One-off events have no rule. A Bear
  Hunt record (step 5) links to the instance it came from.
- **Damage calculator inputs and formula** are researched when step 5's plan is written, from community sources; if
  no trustworthy formula is found, the calculator is dropped from step 5 rather than guessed.

## 3B. Additions from the community-tools research (*Claude's calls*, owner asked for self-directed improvements)
Full list and sources: `2026-11-15-ideas-backlog.md`.
- **Step 3 (event sign-ups)** also gets: availability by UTC hour with a turnout heatmap for the owner; troop tier and
  Truegold level as optional sign-up questions with a tier grid; CSV export and "copy summary for chat"; a
  "copy your edit link" so a member can change their entry from another phone; after the event, the owner marks
  attendance (joined / no-show), shown as reliability per member.
- **Step 3** also gets a **game calendar**: daily reset countdown (UTC, time set in admin), today's and upcoming
  events from the owner's repeat rules, shown on Home and the Events page.
- **Step 4 (History)** also gets a **"quiet members" review list**: Recent signals / Quiet / Not enough data, needs at
  least 7 days of snapshots (threshold in admin), worded as "signals, not login times".
- Any future calculator follows the backlog's static-data rules (owner-editable tables, source and checked-on date
  shown, nothing copied without a licence).

## 4. Parked or dropped
- **Community translation platform** (Crowdin / Weblate / Tolgee, "help translate" link): parked by the user
  2026-11-15. Note for later: the repo is private, so it means self-hosting Weblate or making the repo public.
- **remoteapps translation module** (`TRA_Translation`): dropped, see rule 3.
- **Syncfusion** (PDF/Excel): dropped; it needs a commercial licence and CSV covers exports.
- **WhatsApp alerts** (remoteapps Twilio): dropped for now; paid per message. Could be another notification channel
  behind step 6a later.

## 5. Left to the builder
- Table and migration design, service boundaries, and the exact lineup-balancing and slot-assignment algorithms
  (keep them pure and unit-tested; show members why they got their slot or row).
- Which gift-code sources ship as defaults (verify each is publicly reachable without bypassing protection).
- Splitting any step into more than one pull request.
- Each step's plan records its defaults in `decisions.md`.
