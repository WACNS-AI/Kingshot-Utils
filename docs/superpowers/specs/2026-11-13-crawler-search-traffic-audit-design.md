# Crawler, name search, traffic log, IP blocking and audit log

Date: 2026-11-13. Status: approved by the owner ("make everything configurable").

## Goals

1. Look players and alliances up by **name** as well as by ID / kingdom + tag.
2. A **crawler** that walks kingdoms → alliances → players and stores what it finds, and re-fetches **everything stored**
   on a configurable interval.
3. **Admin** in the main top menu for owners.
4. A **request log** of every request (IP, user agent, device, location, endpoint, status, timing, user) with retention
   (including forever), a summary with charts and a filterable table.
5. **Block / unblock** accounts (exists: ban) and IP addresses / networks.
6. An **audit log** of every admin action and sign-in event.

Everything is stored in MySQL and every knob is an admin setting.

## API facts that shape the design (measured 2026-11-13)

- No name search exists in MightPulse; `/kingdoms?q=` filters kingdoms only. Name search is local, over stored data.
- `/kingdoms` lists 2,616 kingdoms. A kingdom has ~25k players and ~600 alliances, but ranking boards return at most
  **100 rows** (`limit <= 100`), and there is no "all alliances of a kingdom" endpoint. The crawler can therefore discover
  the top N (≤100) alliances and top 100 players per board in each kingdom.
- `/alliances/{kid}/{tag}?include=info,roster` returns every member (≈90) with uid, governor id, nickname, power, kills.
  One call indexes a whole alliance.
- `/players?ids=` takes 50 ids per call, so full player details cost 1 call per 50 players.
- Quota per key: 120 calls/minute, 10,000/day. A kingdom costs ~100–150 calls; all kingdoms ~300k calls (≈ a month
  with one key). The crawler is therefore budgeted and resumable, and its scope is a setting.
- `max_age` must be ≥ 60.

## 1. Search index

Tables (migration 0012):

- `search_players(governor_id BIGINT PK, uid BIGINT NULL, nick_name VARCHAR(100), kid INT NULL, alliance_tag VARCHAR(20) NULL,
  power BIGINT NULL, updated_utc)`, FULLTEXT ngram on `nick_name`, index on `kid`.
- `search_alliances(kid INT, tag VARCHAR(20) BINARY, aid BIGINT NULL, name VARCHAR(100), power BIGINT NULL,
  member_count INT NULL, updated_utc, PK(kid, tag))`, FULLTEXT ngram on `(name, tag)`.

`SearchIndex` is fed from every stored copy (`StoredResourceStore.SaveAsync` calls it, best-effort): player, player batch,
alliance (info + every member), and ranks boards (alliance rows and player rows). Normal visitor lookups and the
crawler both grow it.

Lookups:
- Players box accepts a governor ID (live lookup, unchanged) **or** a name → `/players/search?q=` results list
  (nickname, kingdom, alliance, power), best match first, linking to the player page.
- Alliances get a search box: name or tag → `/alliances/search?q=` (tag, name, kingdom, power, members).
- A name shorter than `SearchMinChars` is rejected with a hint; results are capped at `SearchMaxResults`.

## 2. Crawler

`CrawlerJob` (BackgroundService) works a persistent queue, `crawl_queue(resource_key PK, kind, kid, due_utc,
attempts, last_attempt_utc, last_outcome, discovered_utc)`, and counts its calls in `crawl_calls(day DATE PK, calls)`.

Each tick (every `CrawlerTickSeconds`), while enabled and within budget:
1. **Seed** the kingdoms in scope (`Home`, `List` of ids, or `All`, the last paged from `/kingdoms`) as `kingdom:{kid}`.
2. If `CrawlerRefreshStored`: enqueue every stored resource older than `CrawlerIntervalHours` (the "refresh everything" sweep).
3. Take the due items, oldest first, up to the per-minute limit, and refresh each one through the existing refresher
   at `CallPriority.Background` (so the visitors' daily reserve stays untouched):
   - `kingdom` → fetch kingdom; fetch the `alliance_power` board; enqueue its top `CrawlerAlliancesPerKingdom` alliances;
     if `CrawlerTopPlayers`, fetch the `personal_power` board.
   - `alliance` → fetch alliance with roster (indexes every member); if `CrawlerPlayerDetails`, enqueue members.
   - `player` → gathered into batches of 50 and fetched with full details.
   - anything else (stored sweep) → refreshed as is.
4. Outcome: Ok → due again after `CrawlerIntervalHours`; Pending → retry after `CrawlerRetryMinutes`; NotFound → due after
   the interval (kept, not hammered); other failures → back-off `CrawlerRetryMinutes × 2^attempts` (capped at the interval).
   Out of keys / quota / breaker open → the tick stops.

Budget: `CrawlerMaxCallsPerDay` (UTC day) and `CrawlerMaxCallsPerMinute`. The pool's interactive reserve applies on top.

Admin → **Crawler** page: all crawler settings; status (enabled, queue by kind, due now, calls today / limit, last tick,
last error); buttons: run a tick now, reseed, clear queue.

## 3. Admin in the top menu

Owners see an **Admin** item in the top navigation (next to the sections), marked current on `/admin*`. The account
menu entry stays. The admin tab bar gains **Crawler**, **Traffic**, **Blocking**, **Audit**.

## 4. Request log

`RequestLogMiddleware` runs right after forwarded headers. For each request it records (after the response):
`utc, method, path, query (redacted), status, duration_ms, ip, country, region, city, user_agent, device, os, browser,
is_bot, is_static, user_id, is_owner, referer`. Entries go through a bounded channel to `RequestLogWriter`, which inserts
in batches (dropped, never blocking, if the database falls behind) and prunes past retention hourly.

- Location comes from Cloudflare headers (`CF-IPCountry`; with the "Add visitor location headers" managed transform also
  `cf-region`, `cf-ipcity`), trusted only when the request arrived through a trusted proxy (the forwarded-headers
  middleware set `X-Original-For`).
- Device / OS / browser / bot come from a small built-in user-agent parser (no new dependency).
- Query values whose names look secret (`code`, `state`, `token`, `password`, `secret`, `key`) are replaced by `***`.

Settings: `RequestLogEnabled`, `RequestLogRetentionDays` (0 = forever), `RequestLogStaticFiles`, `RequestLogBots`,
`RequestLogOwner`, `RequestLogQueryStrings`.

Admin → **Traffic**: range picker (24 h / 7 d / 30 d / custom); totals (requests, unique IPs, signed-in users, errors,
median time); charts (requests over time, top pages, countries, devices, browsers, status classes); a filterable, paged
table (IP, path, status, country, user, bot, static, date range) where each row offers **Block IP** and filters by IP/user.

## 5. Blocking

- Accounts: existing ban / unban in Admin → Users (signs the account out, refuses sign-in). Users rows link to that
  user's traffic.
- IPs: `ip_blocks(id, network VARCHAR(50) UNIQUE, reason, created_utc, created_by_user_id, expires_utc NULL)`. A network is
  one address or a CIDR range. `IpBlockMiddleware` (after forwarded headers, before everything else) answers blocked
  clients with a 403 "access blocked" page (`IpBlockMessage` configurable). Loopback is never blocked, and the owner
  cannot block the address they are using. Admin → **Blocking**: list, add (IP/CIDR, reason, optional expiry), remove.

## 6. Audit log

`audit_log(id, utc, actor_user_id NULL, actor_name, actor_admin_cookie, ip, action, target, details TEXT, outcome)`.

- An MVC filter on every owner-policy controller records each POST: action (`Controller.Action`), route target, form
  fields with secrets redacted (anything named like password, secret, key, token, antiforgery), and the outcome (the
  redirect's `done=` / `error=` or the status code). This covers every admin action without per-action code.
- Explicit entries: admin sign-in (success and failure), admin sign-out, user sign-in / sign-out / account deletion,
  owner claim, crawler start / stop by settings.
- Setting `AuditLogRetentionDays` (0 = forever, the default).

Admin → **Audit**: filter by action, actor, IP, date; paged.

## Settings added (`SiteSettings`, edited on the page that owns them)

| Setting | Default | Range |
|---|---|---|
| CrawlerEnabled | false | |
| CrawlerScope | Home | Home / List / All |
| CrawlerKingdoms | [] | kingdom ids |
| CrawlerIntervalHours | 24 | 1–720 |
| CrawlerMaxCallsPerDay | 5000 | 0–1,000,000 |
| CrawlerMaxCallsPerMinute | 60 | 1–1000 |
| CrawlerTickSeconds | 30 | 5–3600 |
| CrawlerAlliancesPerKingdom | 100 | 0–100 |
| CrawlerTopPlayers | true | |
| CrawlerPlayerDetails | false | |
| CrawlerRefreshStored | true | |
| CrawlerRetryMinutes | 15 | 1–1440 |
| SearchMinChars | 2 | 1–20 |
| SearchMaxResults | 25 | 5–200 |
| RequestLogEnabled | true | |
| RequestLogRetentionDays | 30 | 0 (forever)–3650 |
| RequestLogStaticFiles | true | |
| RequestLogBots | true | |
| RequestLogOwner | true | |
| RequestLogQueryStrings | true | |
| IpBlockMessage | null | ≤ 280 chars |
| AuditLogRetentionDays | 0 | 0 (forever)–3650 |

## Build order

admin menu → audit log → request log → IP blocking → search index + search pages → crawler. Each part ships with tests
and its own commit.
