# Kingdom feeds: transfers, appointments, maps (2027-01-01)

**Status:** waiting for the owner's approval. Nothing is built.

MightPulse added three kinds of data on 2026-12-30: who moved between kingdoms, who holds which office, and kingdom maps.
This spec adds each as a separate feed, off until the owner switches it on in admin. It covers roadmap items A12 (transfers),
the start of A13 (transfer centre) and B7 (throne history), and prepares D14 (alliance map).

Facts about the API come from its docs, re-read on 2027-01-01. Section 8 lists what the docs leave open.
It builds on PR #387, which counts requests the way MightPulse bills them.

## 1. Decisions for the owner

| # | Question | Recommended | Alternative |
|---|---|---|---|
| 1 | Which transfer groups do we keep? | **The home kingdom's group.** One request covers every kingdom in it (group 6 of November 2026 is kingdoms 1427 to 1689) | All groups: every kingdom in the game, 24 more requests per group on a live transfer day, and up to 15,000 rows per group and month. It stays a setting either way |
| 2 | How does data for other kingdoms arrive? | **A "Load it now" button**, with a daily cap. Opening a page never spends a request | Load when a page is opened: simpler for visitors, but every unknown kingdom viewed costs a request per feed |
| 3 | How big is the first map? | **Cities and buildings, coloured by alliance.** A new scan is for the owner only | Also gathering tiles and camps (bigger answers, stale within hours), or leave maps for a later stage |

## 2. Approaches considered

- **Transfers.** *Group answer* (chosen): one request for the whole group, up to 3 MB unpacked, read by a job into a table.
  *Kingdom answer*: small, but one request per kingdom and month; used only for "Load it now" and for months without groups
  (September 2026). *Our own snapshots*: free, but they only see players we already track.
- **Reading.** *A job plus a button* (chosen): the cost is known in advance and capped. *On page view*: the cost follows traffic.
- **Storage.** *Own tables* (chosen): a player who asks to be removed can be deleted, and large answers stay out of the memory
  cache. *The general stored copy* (`stored_resources`): less code, but one block of text that cannot be cleaned per player.

## 3. What all three share

- **Switch.** `transfers.enabled`, `appointments.enabled`, `maps.enabled`, all `false`. Off means no job, no request, no page and
  no section on the kingdom page. Stored data stays until its retention ends.
- **Admin page.** Data sources → **Kingdom feeds** (`/admin/kingdom-feeds`): one panel per feed with its switch and settings, last and next read, last error,
  rows stored and requests today. Switching on goes through the existing quota check, which shows the added cost first.
- **Test read.** A button per feed (owner only, works while the feed is off) makes one real call, saves nothing, and shows
  whether the answer was understood, fields we do not know, and how many requests it was billed. This settles section 8 before
  a feed goes live, without a developer touching a key.
- **Load it now.** For signed-in visitors (`kingdom.feed-load`), one request a press, built like the existing button for the game
  calendar: a daily cap for the whole site, a daily cap per person, and no reload while the copy is younger than
  `load_min_age_minutes`. The button shows when nothing is loaded or the copy may be loaded again; otherwise the page says when.
  The site cap is counted from `api_calls`, so a restart does not reset it.
- **Budget.** The jobs use background priority, so they never touch the visitors' daily reserve, and they share the background
  daily budget. New source tags: `transfers`, `appointments`, `maps`, and `feed-load` for the button. Each feed adds its lines to
  the quota planner and a `quota.cost.<kind>` setting for each new kind of call.
- **Failures.** Logged and shown in admin; the next interval tries again. No feed switches itself off.
- **Privacy.** Players on the removal list are left out before saving and filtered again when read. An opt-out deletes their
  stored rows. A row that names a player without a governor ID is not saved, because it could not be matched to a removal.
  New tables are listed on the privacy page.
- **Other gates.** Pages of another kingdom keep following `kingdom.browse-other`.
- **Texts.** English and Arabic. Visitors see "as of {time}", never the provider's name.

## 4. Transfers (first PR)

**Pages**
- Kingdom page: a "Transfers" section with the latest transfer's players in, out, net power, and the strongest arrivals.
- `/kingdoms/{kid}/transfers?month=2026-11`: everyone in and out with power, Town Center, alliance and the other kingdom, plus a month picker.
- `/transfers/{month}`: the kingdoms of the stored group ranked by net power, with players in and out.

**Calls**

| Call | Kind | Used for |
|---|---|---|
| `GET /transfers` | `transfers` | Which transfers exist, their dates and groups |
| `GET /transfers/{month}/groups/{n}` | `transfergroup` | The job |
| `GET /kingdoms/{kid}/transfers/{month}` | `kingdomtransfers` | "Load it now", and months without groups |

`GET /kingdoms/{kid}/transfers` is not used: the first call already gives the months.

**Refresh.** The list of transfers every 6 hours. While a transfer runs, the group every hour. After it ends, once a day for
3 days, because moves are noticed late; then never again. The first run also reads the last 3 transfers once.

**Stored**
- `transfer_windows`: month, name, dates, groups.
- `transfer_moves`: one row per month and player with uid, governor ID, name, alliance tag, power, Town Center, from, to, noticed at.
- `transfer_loads`: what was read and when, so a page can tell "nobody moved" from "not loaded". A `transfer_not_found` answer is remembered as "no transfer recorded".
- A new answer replaces the moves of the kingdoms it covers, so players who went back disappear.
- A read made after the end plus the settle days is final. An earlier one is marked "may be incomplete", and for kingdoms the job does
  not follow, "Load it now" can complete it.
- Kept 24 months. A full group is about 3 MB per month.

**Next to Intel.** The change feed already notices a move when a tracked player's kingdom changes, and sends the target alert.
That stays the only source of change events and alerts; this feed writes neither, so nothing is reported twice.

| Setting | Default | Meaning |
|---|---|---|
| `transfers.enabled` | off | The switch |
| `transfers.groups` | `home` | `home`, `tracked` (also the groups of the KvK opponent and of kingdoms members track) or `all` |
| `transfers.index_hours` | 6 | How often the list of transfers is read |
| `transfers.live_minutes` | 60 | How often a group is read while a transfer runs |
| `transfers.settle_days` | 3 | Daily reads after the end |
| `transfers.backfill_months` | 3 | Past transfers read once |
| `transfers.keep_months` | 24 | 0 keeps everything |
| `transfers.load_max_per_day` | 100 | "Load it now" for the whole site; 0 hides the button |
| `transfers.load_max_per_user_per_day` | 10 | The same per person |
| `transfers.load_min_age_minutes` | 60 | A younger copy is not loaded again |
| `transfers.top_shown` | 5 | Arrivals on the kingdom page |

## 5. Appointments (second PR)

**Pages**
- Kingdom page: an "Offices" section with the king and the ministers. When the king comes from another kingdom, it says so.
- `/kingdoms/{kid}/offices`: every seat with its holder and since when, and the kings and ministers before them.

**Call.** `GET /kingdoms/{kid}/appointments`, kind `appointments`. The job sends `wait=0`: it gets the stored copy at once, and if an update is on its way it asks again on
a later tick within 10 minutes, which is free. Only the button waits (20 seconds by default). Leaving `wait` out would hold every call for up to 20 seconds.

**Refresh.** Home kingdom every hour, the KvK opponent every 6 hours while there is one, and kingdoms that members track once a day, up to 10.

**Stored**
- `kingdom_office_terms`: kingdom, office, holder (uid, governor ID, name, tag, kingdom, power, Town Center), appointed at, first and last seen, ended. A term ends when a later read shows another holder or an empty seat.
- `kingdom_office_reads`: last read per kingdom and the list of seats, so empty seats can be shown.
- An answer with `updated_at: null` (nothing newer than 6 hours) changes nothing.
- Kept 365 days after a term ends.

Office titles are translated by `office_id`; an unknown office shows the title from the answer.

| Setting | Default | Meaning |
|---|---|---|
| `appointments.enabled` | off | The switch |
| `appointments.home_minutes` | 60 | 30 at least: the source keeps a copy that long |
| `appointments.opponent_minutes` | 360 | 0 leaves the opponent out |
| `appointments.tracked_cap` | 10 | Tracked kingdoms read daily; 0 for none |
| `appointments.show_punishments` | off | The six punishment seats. Off: neither shown nor stored |
| `appointments.keep_days` | 365 | 0 keeps everything |
| `appointments.load_max_per_day` | 100 | "Load it now" for the whole site |
| `appointments.load_max_per_user_per_day` | 10 | The same per person |
| `appointments.load_min_age_minutes` | 60 | A younger copy is not loaded again |
| `appointments.load_wait_seconds` | 20 | How long the button may wait |

## 6. Maps (third PR, needs a Mighty key)

**Page.** `/kingdoms/{kid}/map`: a map to pan and zoom, with a dot per city and a square per building, coloured for the largest
alliances and grey for the rest. Tapping a city shows its name, alliance, power and Town Center. Below it, a list of
alliances with their number of cities and headquarters position: the same information without the drawing, also for screen
readers and low-data mode. The kingdom page links to it.

**Calls.** `GET /kingdoms/{kid}/map?include=cities,buildings` (kind `kingdommap`) and `POST /kingdoms/{kid}/map/refresh` (kind `maprefresh`).

**Refresh.** The source scans every kingdom once a day. We read the home kingdom and the KvK opponent once a day each.
Others come through "Load it now". A new scan is a separate button, for the owner only (`kingdom.map-refresh`), at most 5 a day.

**Stored.** `kingdom_maps`: only the newest map of each kingdom, compressed (about 100 KB, up to 1 MB), for 14 days.
Shields and fires are not stored: a map up to a day old would show them wrongly.

**Who sees it.** The new key `kingdom.map` (signed-in) *and* the existing `player.location`, both checked on the server for the
page and its data. Players on the removal list have no dot; an opt-out rewrites the stored maps that hold them.

**Limits per account.** 50 different kingdoms and 50 scans a day, one scan every 10 minutes, on top of normal requests.
- Map calls go only to accounts recorded as Mighty. A kingdom stays with the account that first read it that day, because reading it again there takes no new slot.
- **A refused map must not stop everything else.** Today the key pool blocks the whole account after any 429 and counts a 503 as a key failure. With
  `map_kingdom_limit`, `map_refresh_cooldown`, `map_refresh_day_limit`, `map_refresh_busy` and `map_refresh_paused`, only that kind of call waits on that account, for as long as the source says. That respects the source's limit; the feed is not pausing itself.
- Admin shows the kingdoms and scans left per account, from `/usage` and `X-Map-Kingdoms-Remaining`.

| Setting | Default | Meaning |
|---|---|---|
| `maps.enabled` | off | The switch |
| `maps.parts` | `cities, buildings` | `tiles` and `camps` can be added to what is read; drawing them is not in this version |
| `maps.home_hours` / `maps.opponent_hours` | 24 / 24 | 0 leaves that kingdom out |
| `maps.load_max_per_day` | 20 | "Load it now" for the whole site |
| `maps.load_max_per_user_per_day` | 3 | The same per person |
| `maps.load_min_age_minutes` | 1440 | A day, as the source scans once a day |
| `maps.refresh_max_per_day` | 5 | New scans; 0 hides the button |
| `maps.keep_days` | 14 | |
| `maps.alliances_coloured` | 12 | Alliances with their own colour |

## 7. Requests per day

With the default settings. "Busiest" is a day inside a transfer, with a KvK opponent and 10 tracked kingdoms.

| Feed | Formula | Quiet day | Busiest day |
|---|---|---|---|
| Transfers | 24 / `index_hours`, plus (1440 / `live_minutes`) × groups while live | 4 | 28 |
| Appointments | 1440 / `home_minutes`, plus 1440 / `opponent_minutes`, plus tracked kingdoms | 24 | 38 |
| Maps | one per kingdom and day | 1 (Mighty) | 2 (Mighty) |

| | Free account (5,000 a day) | Mighty account (30,000 a day) |
|---|---|---|
| Quiet day | 28 | 29 |
| Busiest day | 66: 1.3 % of the day, 3.3 % of what the reserve leaves | 68: 0.2 % of the day, 0.3 % of what the reserve leaves |
| Maps | Not available, nothing is sent | 2 of 50 kingdoms |
| "Load it now" at most | 200 | 220, and 20 more of the 50 kingdoms |

- The reserve is counted at its default of 3,000 requests; the quota planner uses the live value.
- One-time cost when transfers are switched on: 3 requests.
- The quota planner knows normal days and KvK prep days, not transfer days. It counts the live transfer reads and the full
  "Load it now" caps on both, so the figure shown at switch-on is the highest one, never too low.
- With `transfers.groups = all`, a live day costs 4 + 24 × the number of groups. The docs do not say how many there are; the first test read shows it.

## 8. To confirm with the test read

The docs shorten their examples, and in November a live check disagreed with them about a cost. Until a test read confirms them, these are assumptions:
- the exact fields of each answer and of `/usage` → `map`;
- one billed request for a transfer group, an appointments read and a map read;
- that the second appointments call is free;
- what `GET /transfers` says for a month without groups;
- the office numbers and titles (the docs show only 1, King, and 2, Chief Minister).

An unknown or missing field never breaks a page: that value shows as not available.

## 9. Building it

Three stacked PRs, each with one migration (its number is fixed at merge), its texts, tests and planner lines:

1. `feat/feed-transfers`, on `fix/crawler-api-costs` until #387 merges. Also brings the admin page, test read, "Load it now", and compressed
   answers for the API client. Compression applies to every call; it changes the size on the wire, not the content.
2. `feat/feed-appointments`, on 1.
3. `feat/feed-maps`, on 2. Also brings the first POST call and the per-kind limits in the key pool.

**Each PR is ready when** CI is green; with the switch off, a test proves that no request, page or section appears; removed players appear nowhere;
the planner shows the busiest day of section 7; and the pages work in Arabic, right to left, on a phone width (checked by the journeys on CI).
The owner merges, runs the test read, then switches the feed on.

**Not included:** alerts for transfers or offices, transfer predictions and power caps (rest of A13), shields on the map,
gathering tiles and camps on the map, map history, and the KvK opponent page using this data.

**Calls made without asking** (say so if you disagree): punishments are off by default; offices and transfers are open to
everyone who can open the site; maps need sign-in and the location permission;
the caps per person and the reload ages above; the planner counts the highest day.
