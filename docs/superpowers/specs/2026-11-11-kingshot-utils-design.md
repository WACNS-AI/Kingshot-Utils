# Kingshot Utils — Design

Date: 2026-11-11
Status: draft, awaiting approval (builder check done, answers folded in)

## 1. Intent

A website for Kingshot players, built first for the owner's alliance, for:

- **tracking opponents**: players, alliances and kingdoms they face, especially in KvK
- **managing the alliance roster**: who's in it, how strong they are, how they're developing
- **insights**: change over time (growth, stalling, who moved where) that the game and MightPulse don't show directly

All game data comes from the MightPulse API (`https://api.mightpulse.com/v1`), an unofficial Kingshot fan-site API. The owner has a **Mighty (Pro) subscription**, so every endpoint, including KvK and events, is available.

Users are ordinary Kingshot players on phones who are **not comfortable with Discord** or other extra apps. The site must be simple and mobile-first.

## 2. Goals

1. Expose every MightPulse API capability through a usable UI (players, alliances, kingdoms, leaderboards, KvK, events).
2. Add what MightPulse lacks: history/snapshots, a watchlist, growth insights, comparisons, and a kingdom map.
3. Keep the API key secret, server-side only.
4. Stay comfortably within API rate limits.
5. Be structured so access restriction can be added later without a rewrite (see §6).

## 3. Non-goals (for now)

- **Payments, email/password sign-in and roles beyond the basic set.** Accounts exist now (Google, Discord and Facebook sign-in; see `2026-11-12-accounts-stored-data-design.md`), but payments, email/password and extra roles are not built for now. Access to features is controlled per feature, not site-wide.
- Official game data, real-time combat data, or anything the API doesn't provide (terrain, buildings, map artwork).
- Using the API's activity fields (`online`, `last_active_at`, `last_login`), which MightPulse documents as unreliable. Don't show them as "last online".
- Native mobile apps.
- A Discord bot, for now. It's planned for a later stage, and the foundation is designed for it (§7.18).

## 4. Anti-goals (failure even if it works)

- Leaking the API key to the browser or a public repo.
- Burning through the daily API quota so that pages stop working.
- A desktop-only UI that's painful on a phone.
- Requiring users to install or sign into Discord or anything else.

## 5. Constraints and facts about the API

- Base URL `https://api.mightpulse.com/v1`, auth `Authorization: Bearer kss_...` (or `X-Api-Key`).
- Mighty limits: **120 req/min, 10,000 req/day** (day resets 00:00 UTC). 429 with `Retry-After` when exceeded. Rate-limit headers on each response; `GET /v1/usage` is free.
- A repeat call for the same player/alliance within 10 minutes is free (`X-Free-Followup: 1`).
- `GET /v1/players?ids=` batches up to 50 players as one request.
- Responses carry `ok, fresh, cached_at, age_seconds, refresh, retry_after`. Stale data triggers a background refresh. New players can return **202 pending** with `Retry-After`. 503 `lookup_failed` if the in-game lookup fails.
- Data may be up to ~1 hour old by default.
- No history: the API only returns current state.
- Alliance tags are case-sensitive and require the kingdom ID (`/alliances/{kid}/{tag}`).
- No OpenAPI spec. The reference is the HTML doc at `https://api.mightpulse.com/`.

Endpoints in use:

| Endpoint | Used for |
|---|---|
| `GET /players/{id}` (`include=base,heroes,ranks,gov_gear`, `id_type`, `wait`, `max_age`) | Player page |
| `GET /players?ids=` | Comparisons, snapshots, roster detail |
| `GET /alliances/{kid}/{tag}` (`include=info,roster,members_base,members_full`) | Alliance page, map, snapshots |
| `GET /kingdoms` (paged) | Kingdom browser |
| `GET /kingdoms/{kid}` (`include=boards`) | Kingdom page |
| `GET /kingdoms/{kid}/ranks?board=` | Leaderboards, map source |
| `GET /kingdoms/{kid}/events` | Events calendar |
| `GET /kingdoms/{kid}/kvk`, `/kvk/scores` | KvK page, home |
| `GET /kvk/matchups` | Season matchups |
| `GET /usage` | Admin quota display, throttling |

## 6. How it gets made (decided)

- **Platform:** the existing ASP.NET Core MVC project (`Kingshot-Utils`, .NET 10), server-rendered Razor views. *(Claude's call; the user accepted.)*
- **API access:** only from the server, through one typed client service. MightPulse keys live in an encrypted pool managed from the admin page; `MightPulse:ApiKey` in configuration is only imported once if the pool is empty (`2026-11-12-accounts-stored-data-design.md` section 8). Keys are never committed.
- **Storage:** **MySQL** 8.0+ (user decision, 2026-11-12), for snapshots, the watchlist, settings and all feature data. Game data is stored MySQL-first: pages read the stored copy, show a "Last update" time, and a shared plan-aware refresh rule decides when to call the API again (`2026-11-12-accounts-stored-data-design.md` section 6).
  - **Data access uses the user's own foundation** (`RemoteApps.Lib/Foundation/MySQL_Connection.cs`), modernized (user decision): MySqlConnector, a retry on deadlock and lock-wait timeout, and an optional read-only connection. It's async, injected through DI and configured from settings, and maps rows with Dapper.
  - Don't HTML-encode values on save; Razor encodes on output.
  - Never use the hard-coded credentials in that library's `Globals.cs`.
  - Schema changes are numbered `.sql` migration files applied on startup.
  - Use `utf8mb4` and `utf8mb4_0900_ai_ci` everywhere, so Arabic and emoji in nicknames store correctly.
- **Background work:** hosted background services inside the app for snapshots and map refresh. *(Claude's call; the user accepted.)*
- **Charts:** a client-side chart library. *(Claude's call; the user accepted.)*
- **Languages:** **English and Arabic at launch, with more languages to be added later** (user decision). Use ASP.NET Core localization from day one: every UI string goes through resource files, the culture is chosen by a visible language switcher and remembered in a cookie, and layouts support **RTL** (`dir="rtl"`, Bootstrap RTL CSS, logical CSS properties). Numbers and dates are formatted per culture. Adding a language should mean adding a resource file and a switcher entry, nothing more. Game data from the API (names, hero names, board labels) is shown as the API returns it. Use stable IDs/slugs internally, never display strings.
- **Hosting:** **not decided yet** (user). *Claude's call:* build it host-agnostic. Ship as a Docker container (also runnable directly with `dotnet run`), plus a `docker-compose.yml` that runs the app together with a MySQL 8 container on a persistent volume. The app can also point at any existing MySQL server through its connection string. All secrets and paths come from environment variables or config. Background jobs must tolerate restarts and idle shutdowns: on startup, each job checks when it last ran and catches up on any missed snapshot or refresh. Assume a single instance. Scale-out is a non-goal.
- **Owner admin** *(Claude's call)*: the owner is an account with the `owner` role, claimed once by signing in with a provider and entering the owner password. A break-glass owner password sign-in (`/admin/login`) remains for recovery. Anything that changes shared state or spends quota on purpose is owner-only, and it is managed from the admin page (§7.15). Viewing is governed by the per-feature access panel below.
- **Access:** superseded by the user decision of 2026-11-12: visitors can sign in with Google, Discord or Facebook, each switchable by the owner in admin. Access control is **per feature** (public, signed in, or a plan), set in the Feature access panel. See `2026-11-12-accounts-stored-data-design.md` (sections 5 and 7). The earlier ideas of an invite code or governor ID and password are not pursued.

## 7. Features

### 7.1 Settings ("home" config)
The site owner sets a **home kingdom** and **home alliance (kid + tag)** on the admin page (§7.15). Home and several defaults use these.

### 7.2 Home
- Home alliance and kingdom at a glance: power, member count, power rank.
- Current KvK matchup and live prep score with per-day breakdown.
- Upcoming events for the home kingdom.
- Recent notable changes from insights (§7.9), for example the biggest growers this week.

### 7.3 Players
- Lookup by governor ID, with `uid` also supported.
- Profile: base info and alliance, ranks/leaderboards, arena defence heroes (level, stars, skills, exclusive gear, gear), governor gear (handle `hidden`).
- Handle 202 pending (show "fetching from game, retrying…" and auto-retry), 404, and 503.
- Show data age (`age_seconds` / `fresh`).
- "Add to watchlist" button.
- **Compare:** select up to 50 players and show them side by side.

### 7.4 Alliances
- Lookup by kingdom + tag.
- Info plus a full roster table, sortable by power, kills, TC level and alliance rank.
- Links from roster rows to player pages.
- "Add to watchlist".
- **Compare two alliances:** totals, averages, distribution of power and TC levels.

### 7.5 Kingdoms
- Paged browser of all kingdoms.
- Kingdom page: all stats (activity, health, power gain, board totals, etc.).
- **Leaderboards:** all ~26 boards, selectable. Rows link to player or alliance pages.

### 7.6 KvK
- Matchup for any kingdom (default: home), with the opponent.
- Live prep scores per day with status, refreshed every 5 minutes. Handle `scores_unavailable`.
- All matchups for the current season.

### 7.7 Events
- Calendar of a kingdom's events grouped by category, shown in the viewer's local time.

### 7.8 Watchlist
- A site-wide list of players and alliances being tracked. It's shared, since there are no accounts yet. Anyone can view it. Only the owner (owner password, §6) can add or remove entries, so the "Add to watchlist" buttons appear only to the owner.
- Watched items and the home alliance's members get snapshotted (§7.9).

### 7.9 Insights (history)
- A background job takes **periodic snapshots** of:
  - the home alliance roster plus members' base stats
  - watched alliances and their rosters
  - watched players
- Store power, kills, TC level, alliance membership and selected ranks per snapshot.
- Views:
  - growth charts for a player or alliance over time
  - roster changes: joined, left, moved alliance
  - top growers and stallers over 7 and 30 days
  - "what changed since last week"
- Snapshot frequency is the builder's call within the quota budget. Daily is a sensible baseline.
- More views, adopted from kingshot-explorer (*Claude's call*):
  - roster changes, including **renamed** players (detected by stable `uid`)
  - a **"possibly inactive"** list: power unchanged for N days, with N set in admin
  - **daily and weekly top gainers**
- Ideas from draeve.me (*Claude's call*):
  - **Leaderboard history** for the home kingdom: snapshot every board daily (about 26 cheap calls) so any board can be viewed "as of 7, 14 or 30 days ago".
  - **Milestones** feed: home-alliance players crossing power thresholds or town center levels, shown on Home.
  - Roster departures are **flagged, never auto-deleted**.
- *Claude's call:* track alliances by their **permanent alliance ID (`aid`)**, not by tag. Tags change, so history follows the `aid` and the UI shows "renamed from [OLD]". Players are tracked by `uid`.
- *Claude's call:* MightPulse refreshes kingdom boards about once a day, around 01:00 UTC (observed by slowzd/kingshot-bot). Schedule the daily snapshot after that, and use `cached_at` / `age_seconds` so stale data isn't stored as a new day.
- Troop, building and hero-gear power are only published for players on a kingdom's top-100 boards (observed by help-grow). Show "not available" rather than zero, and leave those players out of totals for those stats.
- *Claude's call on snapshot contents:* for everyone tracked, store power, kills, TC level and alliance from cheap roster or batched data. Fetch `ranks` (per-player calls) only for players explicitly on the watchlist.
- *Claude's call:* members who leave the home alliance or a watched alliance keep being snapshotted (by batched player calls) for **30 days**, so "who moved where" works. After that they drop off unless they're on the watchlist.

### 7.10 Kingdom map
- For any kingdom: get top alliances from the `alliance_power` board (up to 100), fetch each roster with coordinates, and plot every member as a dot on the kingdom grid, **coloured by alliance**.
- Filter to selected alliances, for example home vs KvK opponent. Show a legend.
- Tap or hover a dot to see governor, power and alliance, with links to the player and alliance pages.
- Players outside those alliances or unaffiliated won't appear. State this on the page.
- Cached server-side and refreshed every few hours, or on demand when stale. Kingdom map building is the largest API consumer (~100 calls per kingdom), so it must respect the quota budget.
- Grid coordinate bounds and visual style are the builder's call. No game artwork.

### 7.10A Kingdom page ideas taken from mightpulse.com (user asked, 2026-11-12)
Add these to the kingdom page (§7.5) and the KvK page (§7.6). They're built from data the API already gives:
- **Head-to-head snapshot:** mirrored bars comparing the two KvK kingdoms on active players, governor power, kills, troop power, migrant score and Mystic Trial.
- **Prep-day score rows:** one row per day with a numbered day badge, both scores, a split bar and a status (Ended / In progress / Soon).
- **Power concentration:** the share of kingdom power held by the top 1, 10 and 20.
- **Town center division:** a strip of counts per TC level band.
- **KvK history table:** date, opponent, prep result, castle result, king. Built from our own saved KvK results over time (phase 2), since the API only gives the current matchup.
- **"New this week":** newly seen governors in the kingdom (phase 2, from snapshots).

### 7.11 KvK scout report (user asked for it; idea from kingshot-explorer)
- One page that sizes up a KvK opponent kingdom, defaulting to the current opponent:
  - kingdom stats next to the home kingdom's
  - its top alliances with power, members and town center spread
  - its strongest players by power and kills
  - growth trend, from snapshots if the kingdom has been tracked
  - the live prep score
- Starting a scout report for the current opponent also adds the opponent's top alliances to snapshotting for the KvK season, so trends build up. *Claude's call.*
- Shareable link; works on a phone.

### 7.12 Merge planner (user asked for it; idea from nouman11033/merger-kingshot)
- For alliance merges: load the rosters of 2–3 alliances (any kingdoms) side by side, sorted by power.
- Officers tick players to build the merged **"final roster"**, capped at a configurable size (default 100) and always ordered by power. Show running totals: power, count, town center distribution.
- *Claude's call:* the owner creates a merge session from the admin page. It gets a secret **edit link** to share with officers. Anyone with that link can tick players, and everyone viewing it sees changes **live** (SignalR). A separate read-only link can also be shared. Sessions are stored in the database and can be closed or deleted from admin.

### 7.13 Gift codes (user asked for both the list and auto-redeem)
- **Active codes list:** show current Kingshot gift codes with expiry, checked hourly from a public community feed. Candidates are the feed used by Kingshot Atlas or kingshot.net. The builder picks one and makes it swappable in config. The owner can also add or end codes by hand in admin.
- **Auto-redeem:** players register their governor ID (no login, ID only, validated through MightPulse). The owner can bulk-register a whole alliance roster from admin, and turn on a scheduled sync that adds new members of chosen alliances. When a new code appears, the site redeems it for every registered, enabled ID through the official Century Games gift-code redemption page's backend.
  - **This uses an unofficial, undocumented game service** with a low rate limit (about 30/min, per other projects). It may break or change. Treat it as best-effort and isolate it so failures never affect the rest of the site.
  - Results are stored per player per code: success, already redeemed, invalid ID, or failed. Runs are resumable after a restart, and temporary failures are retried later.
  - IDs that keep failing as "invalid" get paused automatically.
  - Players can check their own status by entering their ID: the **code board marks which codes that ID has already claimed** (idea from draeve.me). They can also redeem a single code for their ID right there. Admin shows run progress and per-code results.
  - *Claude's call:* players can remove their own ID with a remove button on the status page. Anyone knowing an ID could remove it, which is acceptable given the low stakes.
- Patterns to borrow: Judson-web/kingshot-auto-redeemer and AnyoneClown/kingshot-explorer, both on GitHub.

### 7.14 Bear Hunt tracker (user asked for it; idea from white-pistachio/bear-hunt-tracker)
- Record each Bear Hunt: date, then per player whether they were expected, whether they joined, damage dealt, rank achieved and row placement.
- A new hunt can **copy the previous roster** and row assignments with attendance and damage reset. Players can be picked from the home alliance roster, which comes from the API.
- Views:
  - attendance rate per player
  - top contributors across recent hunts
  - hunt strength trend (total damage over time)
  - unreliable front-row players
  - promotion candidates: consistent attendance plus rising damage
- *Claude's call:* entering and editing hunts happens behind the owner password, or a separate **officer edit link** set in admin. Viewing is public. Damage is entered by hand, since the API has no Bear Hunt data.

### 7.16 KvK buff scheduler (user asked for it; ideas from draeve.me and kingdom-1241's ministry sign-ups)
- For KvK prep days: the owner opens a schedule for the prep week. It defines which buff each day has, the slot length (default 30 minutes) and the slots per day. Times are in UTC and shown in local time too.
- Players open **one shared link** with no login. They enter their governor ID, which is validated through MightPulse and shows their name. They enter the speedups they'll commit for each day and the times they're available.
- The site **auto-assigns slots**, giving the highest speedup contributions the best slots, with deadlines per day. The owner or officers (edit link) can override, swap or lock assignments.
- A public schedule board shows who has which slot, in each viewer's time zone. An audit log records every change.
- The exact matching rules are the builder's call. Keep them pure and unit-tested, and show players why they got their slot.

### 7.17 Alliance event sign-ups (user asked for it; idea from draeve.me)
- For **Swordland Showdown** and **Tri-Alliance Clash**, built as a generic "team event" so other events can be added in config.
- The owner or officers create an event: date, number of teams and rows per team, and a deadline. Players sign up from one link, in their language, with their governor ID and availability.
- The site **picks captains by power**, balances the rows by power and produces a lineup. Officers can adjust it by hand, then publish it as a shareable page.

### 7.18 Future: Discord bot (user decision: later stage, not built now)
A Discord bot will be integrated later. The foundation must be ready for it:
- **All business logic lives in services**, not in controllers or views: lookups, snapshots, insights, gift codes, schedulers and sign-ups. A bot, running in-process or as a separate process, can call the same services. Controllers stay thin.
- **Domain events** are raised for things a bot would announce: new gift code, member joined or left, milestone, KvK score change, schedule published, event reminder due. They go through an in-process notification abstraction. Today the only consumer is the website. Later a Discord consumer is added without changing the producers.
- **Event reminders** (Bear Trap and others) are modelled now as data (event, time, repeat rule) shown on the site. Their delivery is part of the bot stage.
- **Identity:** player records are keyed by governor ID / `uid`, with room for an optional linked external account (Discord user ID) later. Don't make Discord required anywhere (§1).
- The owner/admin role model should allow adding **per-Discord-server configuration** later. Assume one alliance/server now.

### 7.15 Admin page (controls and configuration)
The user asked for a dedicated admin area for controls and configuration. It sits at its own URL (for example `/admin`), is for the owner account (or the break-glass owner password), uses the same language and RTL support as the rest of the site, and works on a phone.

The detailed contents below are *Claude's call*.

**Admin tabs:** Settings, Controls, Status, Password, API keys, Sign-in providers, Users, Plans, Feature access, Stored data (the last six are described in `2026-11-12-accounts-stored-data-design.md` section 10).

**Sign-in**
- Owner password sign-in (break-glass), using a cookie with sliding expiry and a sign-out button.
- The initial password comes from config or an environment variable. It can be changed from the admin page, in which case its hash is stored in the database and takes precedence.
- Lock out briefly after repeated failed attempts.

**Configuration** (stored in the database so it can be edited live; config file values act only as first-run defaults)
- Home kingdom and home alliance (kid + tag), validated against the API on save.
- Site name and an optional announcement banner shown on every page, for example "KvK prep starts Friday".
- Languages: which are enabled, and the default.
- Snapshot schedule (time of day / interval) and the 30-day follow period for departed members.
- Map refresh interval and which kingdoms auto-refresh.
- Quota budget: the daily share reserved for interactive lookups versus background jobs.
- Per-IP rate limit and the watchlist size cap.
- Cache TTLs, if the builder exposes them.
- Access mode: shows "Public". Other modes are greyed out as "coming later", since this is where the future alliance/people restriction will be configured (§6).

**Controls**
- Watchlist management: add or remove players and alliances, with a search box.
- Run a snapshot now.
- Build or rebuild a kingdom map now, for any kingdom.
- Pause or resume each background job.
- Toggle cached-data-only mode by hand.
- Clear the API response cache.

**Status**
- API usage: minute/day used and remaining, and reset times, from `/usage`. Also the key's tier (Mighty or free), and a "test connection" button.
- API keys: managed in the API keys tab. Keys are editable from the page, stored encrypted in the database (protected by the master key, `Secrets:MasterKey`), and shown only masked after saving; each has its own health and quota.
- Background jobs: last run, next run, result, and recent errors.
- Database connectivity, size (from `information_schema`) and snapshot counts. A button to download a SQL dump backup.

**Admin for the newer features:** merge sessions (create, close, delete, links), gift codes (manual codes, feed source, registered players, bulk alliance registration, alliance auto-sync, run progress, pause redemption), and Bear Hunt (officer edit link, manage hunts).

## 7A0. Visual design (user asked for Impeccable; chosen 2026-11-12)
The visual world is **"Chronicle Thread"**, chosen by the user on the Impeccable decision page:
- linen ground, woad-indigo shell, dyed-wool data colours
- a stitched "chronicle band" of recent kingdom events under the header
- Readex Pro for Latin and Arabic

The direction contract lives in `.impeccable/surfaces/kingshot-utils-views-home-index-cshtml.md`, and product truth in `PRODUCT.md`. `DESIGN.md` is written from the built site at the end of phase 1.

## 7A. General UI (*Claude's call*, ideas from kingdom-1241 and SPB Alliance Hub)
- A **UTC clock** in the header next to local time, since the game runs on UTC.
- All event and reset times are shown in the visitor's own time zone, with UTC available.

## 7B. Data sources: what not to use
Several community projects call `mightpulse.com` website endpoints (for example `/api/kingdoms/{kid}/ingame-ranks`) without a key to save quota. **Don't do that.** It's undocumented, MightPulse's Cloudflare protection blocks it at times, and it can change without notice. Use only the official `api.mightpulse.com/v1` with the key. The only other external sources are the gift-code feed and the redemption service (§7.13).

## 8. API usage strategy

- Game data is stored in MySQL first, with a "Last update" time and one shared plan-aware refresh rule; calls go through the API key pool with per-key quota and circuit breaker (`2026-11-12-accounts-stored-data-design.md` sections 6 and 8).
- Cache API responses server-side (in-memory, with MySQL where persistence across restarts matters) with sensible TTLs to avoid re-fetching on every page view.
- Use batch player calls wherever possible.
- A central throttle in the API client honours rate-limit headers, `Retry-After` and 429s, and reserves daily headroom for interactive lookups so background jobs can't starve them.
- Client timeout must exceed any `wait` value (for example 75s).
- *Claude's call, protecting quota from anonymous visitors:*
  - Per-IP rate limiting on pages that trigger live API calls (ASP.NET Core rate limiter).
  - Kingdom maps are **built on demand only** for the home kingdom, the current KvK opponent's kingdom and kingdoms of watched alliances. Any other kingdom shows its cached map if one exists, and otherwise a "not built yet" message. The owner can trigger a build for those.
  - When the interactive share of the daily quota is used up, the site switches to **cached-data-only mode** and shows a notice, rather than erroring.
  - The watchlist has a size cap, set in config.
- *Claude's call, from Judson-web/kingshot-auto-redeemer:* a **circuit breaker**. After repeated MightPulse failures (5xx or timeouts), stop calling it for a cool-down period and serve saved data. Background jobs check remaining quota via `/usage` before starting large runs such as maps, snapshots or bulk registration.
- Send a descriptive `User-Agent` on all outgoing calls. Cloudflare may reject default client user agents.

## 8A. Build order (*Claude's call*)
The scope is large, so build and ship it in phases. Each phase leaves a working site.

1. **Foundation:**
   - API client (with throttling, caching and circuit breaker), MySQL, localization (EN/AR with RTL), layout, mobile-first UI and the UTC clock
   - admin sign-in and configuration
   - Players, Alliances, Kingdoms and leaderboards, KvK, Events, Home
2. **History:** watchlist, snapshots, insights, the "possibly inactive" list and top gainers.
3. **Map and scouting:** kingdom map and KvK scout report.
4. **Alliance tools:** merge planner, Bear Hunt tracker, KvK buff scheduler and alliance event sign-ups.
5. **Gift codes:** the codes list first, then auto-redeem.
6. *(Later, separate design)* **Discord bot** on top of the services and domain events (§7.18).

Phase 1 must already set up the service layer and the domain-event abstraction from §7.18, even though nothing outside the website consumes them yet.

## 9. Left to the builder

- Page layout and visual design (must be mobile-first), CSS approach, chart library choice.
- Cache TTLs, snapshot schedule, map refresh schedule, the exact quota split between background and interactive use.
- Database schema details.
- URL structure.
- Testing approach.
