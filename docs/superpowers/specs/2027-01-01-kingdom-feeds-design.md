# Kingdom feeds: transfers, appointments, maps (2027-01-01)

**Status:** approved by the owner on 2027-01-01 with the choices in section 1. Not built yet.

MightPulse added three kinds of data on 2026-12-30: who moved between kingdoms, who holds which office, and kingdom maps.
This spec adds each as a separate feed, off until the owner switches it on in admin. It covers roadmap items A12 (transfers),
the start of A13 (transfer centre) and B7 (throne history), and prepares D14 (alliance map).

Facts about the API come from its docs, re-read on 2027-01-01. Section 8 lists what the docs leave open.
It builds on PR #387, which counts requests the way MightPulse bills them.

## 1. The owner's decisions (2027-01-01)

| # | Question | Decision | What it changes |
|---|---|---|---|
| 1 | Which transfer groups do we keep? | **All groups** | Every kingdom in the game. 24 requests per group on a day a transfer runs, and up to about 15,000 rows per group and transfer. It stays a setting |
| 2 | How does data for other kingdoms arrive? | **It loads when a page is opened** | No button. The cost follows traffic, so daily caps and bot rules hold it |
| 3 | How big is the first map? | **Cities, buildings, gathering tiles and camps**, all drawn | Bigger answers. Tiles and camps are out of date within hours, so the map says when it was scanned |

## 2. Approaches considered

- **Transfers.** *Group answer* (chosen): one request for a whole group, up to 3 MB unpacked, read by a job into a table.
  *Kingdom answer*: small, but one request per kingdom and month; used only where no group answer covers the kingdom.
  *Our own snapshots*: free, but they only see players we already track.
- **Reading other kingdoms.** *On page view, with caps* (the owner's choice). *A button*: known cost, one more click.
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
- **Loading on page view.** A page first shows what is stored. It asks the source only when nothing is stored for that kingdom or the copy is
  older than `page_reload_minutes`, and then:
  - the read runs in the visitors' queue, so two people opening the same page cause one request, and it is saved even when the visitor leaves;
  - a feed's own page waits for it within the normal page wait; the kingdom page never waits. Both show "loading" and fill themselves in;
  - an old copy is shown at once while the new one loads;
  - "nothing recorded" and a failure are remembered too, so the next view does not ask again (a failure for `page_retry_minutes`);
  - bots, "stored data only" pages and cached-only mode never cause a read;
  - past the daily cap for the site or for one visitor, the page shows what is stored, or says the data is not loaded yet.
    The site cap is counted from `api_calls`, so a restart does not reset it.
  - who may cause a read is the access key `kingdom.feed-load` (everyone, until the owner changes it).
- **Budget.** The jobs use background priority, so they never touch the visitors' daily reserve, and they share the background
  daily budget. Page loads are visitors' requests. New source tags: `transfers`, `appointments`, `maps` for the jobs and `transfers-page`,
  `appointments-page`, `maps-page` for page loads. Each feed adds its lines to the quota planner and a `quota.cost.<kind>` setting for each new kind of call.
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
- `/transfers/{month}`: the kingdoms ranked by net power, with players in and out, for one group or all of them.

**Calls**

| Call | Kind | Used for |
|---|---|---|
| `GET /transfers` | `transfers` | The job: which transfers exist, their dates and groups |
| `GET /transfers/{month}/groups/{n}` | `transfergroup` | The job: one read per group |
| `GET /kingdoms/{kid}/transfers/{month}` | `kingdomtransfers` | Page view, only for a kingdom no stored group covers |

`GET /kingdoms/{kid}/transfers` is not used: the first call already gives the months.

**A kingdom inside a loaded group never needs its own request**, because the group answer also says when nobody moved. With all groups kept, page views
ask only for transfers without groups (September 2026) and for kingdoms in no group.

**Refresh.** The list of transfers every 6 hours. While a transfer runs, every group every hour. After it ends, once a day for
3 days, because moves are noticed late; then never again. The first run also reads the last 3 transfers once. An answer whose `updated_at` has not
changed writes nothing; otherwise only the changed rows are written.

**Stored**
- `transfer_windows`: month, name, dates. `transfer_groups`: month, group number, first and last kingdom, when it was read, the answer's `updated_at`.
- `transfer_moves`: one row per month and player with uid, governor ID, name, alliance tag, power, Town Center, from, to, noticed at.
- `transfer_loads`: the kingdoms read on page view: when, and with what result (moves, none, not recorded, failed).
- A new answer replaces the moves of the kingdoms it covers, so players who went back disappear.
- A read made after the end plus the settle days is final and never repeated. An earlier one is marked "may be incomplete".
- Kept 12 months. A full group is about 3 MB per transfer, so ten groups and a transfer every two months are about 200 MB.

**Next to Intel.** The change feed already notices a move when a tracked player's kingdom changes, and sends the target alert.
That stays the only source of change events and alerts; this feed writes neither, so nothing is reported twice.

| Setting | Default | Meaning |
|---|---|---|
| `transfers.enabled` | off | The switch |
| `transfers.groups` | `all` | `all`, `tracked` (the groups of the home kingdom, the KvK opponent and kingdoms members track) or `home` |
| `transfers.index_hours` | 6 | How often the list of transfers is read |
| `transfers.live_minutes` | 60 | How often a group is read while a transfer runs |
| `transfers.settle_days` | 3 | Daily reads after the end |
| `transfers.backfill_months` | 3 | Past transfers read once |
| `transfers.keep_months` | 12 | 0 keeps everything |
| `transfers.page_load` | on | Load on page view. Off: pages show stored data only |
| `transfers.page_load_max_per_day` | 100 | For the whole site |
| `transfers.page_load_max_per_visitor` | 20 | A day, per visitor |
| `transfers.page_reload_minutes` | 60 | How old a copy that is not final may get before a view loads it again |
| `transfers.page_retry_minutes` | 10 | Wait after a failed load |
| `transfers.top_shown` | 5 | Arrivals on the kingdom page |

## 5. Appointments (second PR)

**Pages**
- Kingdom page: an "Offices" section with the king and the ministers. When the king comes from another kingdom, it says so.
- `/kingdoms/{kid}/offices`: every seat with its holder and since when, and the kings and ministers before them.

**Call.** `GET /kingdoms/{kid}/appointments`, kind `appointments`. The job sends `wait=0`: it gets the stored copy at once, and if an update is on its way it asks again on
a later tick within 10 minutes, which is free. A page view waits in the background (15 seconds by default), so the visitor gets the updated answer.
Leaving `wait` out would hold every call for up to 20 seconds.

**Refresh.** Home kingdom every hour, the KvK opponent every 6 hours while there is one, and kingdoms that members track once a day, up to 10. Every other kingdom on page view.

**Stored**
- `kingdom_office_terms`: kingdom, office, holder (uid, governor ID, name, tag, kingdom, power, Town Center), appointed at, first and last seen, ended. A term ends when a later read shows another holder or an empty seat.
- `kingdom_office_reads`: last read per kingdom with its result, and the list of seats, so empty seats can be shown.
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
| `appointments.page_load` | on | Load on page view |
| `appointments.page_load_max_per_day` | 300 | For the whole site |
| `appointments.page_load_max_per_visitor` | 30 | A day, per visitor |
| `appointments.page_reload_minutes` | 360 | How old a copy may get before a view loads it again |
| `appointments.page_retry_minutes` | 10 | Wait after a failed load |
| `appointments.page_wait_seconds` | 15 | How long a page load may wait for the update |

## 6. Maps (third PR, needs a Mighty key)

**Page.** `/kingdoms/{kid}/map`: a map to pan and zoom, with a dot per city and a square per building, coloured for the largest
alliances and grey for the rest, gathering tiles coloured by resource, and camps. Each layer can be switched off. Tapping one shows its details: for a city the name,
alliance, power and Town Center; for a tile the resource, level and who gathers; for a camp whose troops they are. Above the map: when it was scanned, and that tiles and camps move within hours.
Below it, a list of alliances with their number of cities and headquarters position, and the number of tiles by resource: the same information without the drawing, also for screen
readers and low-data mode. The kingdom page links to it and never loads a map itself.

**Calls.** `GET /kingdoms/{kid}/map?include=cities,buildings,tiles,camps` (kind `kingdommap`) and `POST /kingdoms/{kid}/map/refresh` (kind `maprefresh`).

**Refresh.** The source scans every kingdom once a day. We read the home kingdom and the KvK opponent once a day each.
Others load when their map page is opened. A new scan is a separate button, for the owner only (`kingdom.map-refresh`), at most 5 a day.

**Stored.** `kingdom_maps`: only the newest map of each kingdom, compressed (about 100 KB, up to 1 MB), for 14 days.
Shields and fires are not stored: a map up to a day old would show them wrongly.

**Who sees it.** The new key `kingdom.map` (signed-in) *and* the existing `player.location`, both checked on the server for the
page and its data. Players on the removal list have no city, tile or camp; an opt-out rewrites the stored maps that hold them.

**Limits per account.** 50 different kingdoms and 50 scans a day, one scan every 10 minutes, on top of normal requests.
- Map calls go only to accounts recorded as Mighty. A kingdom stays with the account that first read it that day, because reading it again there takes no new slot.
- Page views may not use the last `maps.reserve_kingdoms` slots, so the home kingdom and the opponent always get theirs.
- **A refused map must not stop everything else.** Today the key pool blocks the whole account after any 429 and counts a 503 as a key failure. With
  `map_kingdom_limit`, `map_refresh_cooldown`, `map_refresh_day_limit`, `map_refresh_busy` and `map_refresh_paused`, only that kind of call waits on that account, for as long as the source says. That respects the source's limit; the feed is not pausing itself.
- Admin shows the kingdoms and scans left per account, from `/usage` and `X-Map-Kingdoms-Remaining`.

| Setting | Default | Meaning |
|---|---|---|
| `maps.enabled` | off | The switch |
| `maps.parts` | `cities, buildings, tiles, camps` | What is read, stored and drawn |
| `maps.home_hours` / `maps.opponent_hours` | 24 / 24 | 0 leaves that kingdom out |
| `maps.page_load` | on | Load when a map page is opened |
| `maps.page_load_max_per_day` | 30 | For the whole site |
| `maps.page_load_max_per_visitor` | 5 | A day, per visitor |
| `maps.page_reload_minutes` | 1440 | A day, as the source scans once a day |
| `maps.page_retry_minutes` | 30 | Wait after a failed load |
| `maps.reserve_kingdoms` | 5 | Of the 50 a day per account, kept for the home kingdom and the opponent |
| `maps.refresh_max_per_day` | 5 | New scans; 0 hides the button |
| `maps.keep_days` | 14 | |
| `maps.alliances_coloured` | 12 | Alliances with their own colour |

## 7. Requests per day

With the default settings. "Busiest" is a day inside a transfer, with a KvK opponent and 10 tracked kingdoms.
**The docs do not say how many transfer groups there are. The figures below assume 10; the test read shows the real number.**

| Feed | Formula | Quiet day | Busiest day |
|---|---|---|---|
| Transfers | 24 / `index_hours`, plus (1440 / `live_minutes`) × groups while live | 4 | 4 + 24 per group: 244 |
| Appointments | 1440 / `home_minutes`, plus 1440 / `opponent_minutes`, plus tracked kingdoms | 24 | 38 |
| Maps | one per kingdom and day | 1 (Mighty) | 2 (Mighty) |

| | Free account (5,000 a day) | Mighty account (30,000 a day) |
|---|---|---|
| Quiet day | 28 | 29 |
| Busiest day | 282: 5.6 % of the day, 14 % of what the reserve leaves | 284: 0.9 % of the day, 1.1 % of what the reserve leaves |
| Maps | Not available, nothing is sent | 2 of 50 kingdoms |
| Page views, at most | 400: 8 % of the day | 430: 1.4 % of the day, and 30 of the 50 kingdoms |

- The reserve is counted at its default of 3,000 requests; the quota planner uses the live value. The jobs also stay inside the shared background budget (2,000 a day by default).
- The three days after a transfer cost 4 + 1 per group. One-time cost when transfers are switched on: up to 3 per group.
- The quota planner knows normal days and KvK prep days, not transfer days. It counts the live transfer reads (with the stored number of groups, 10 before the first read) and the full
  page-view caps on both, so the figure shown at switch-on is the highest one, never too low.

## 8. To confirm with the test read

The docs shorten their examples, and in November a live check disagreed with them about a cost. Until a test read confirms them, these are assumptions:
- the exact fields of each answer (the docs show no example of a tile or a camp) and of `/usage` → `map`;
- one billed request for a transfer group, an appointments read and a map read;
- that the second appointments call is free;
- how many transfer groups there are, and what `GET /transfers` says for a month without groups;
- the office numbers and titles (the docs show only 1, King, and 2, Chief Minister).

An unknown or missing field never breaks a page: that value shows as not available.

## 9. Building it

Three stacked PRs, each with one migration (its number is fixed at merge), its texts, tests and planner lines:

1. `feat/feed-transfers`, on `fix/crawler-api-costs` until #387 merges. Also brings the admin page, test read, loading on page view, and compressed
   answers for the API client. Compression applies to every call; it changes the size on the wire, not the content.
2. `feat/feed-appointments`, on 1.
3. `feat/feed-maps`, on 2. Also brings the first POST call and the per-kind limits in the key pool.

**Each PR is ready when** CI is green; with the switch off, a test proves that no request, page or section appears; removed players appear nowhere;
the planner shows the busiest day by the formulas of section 7; and the pages work in Arabic, right to left, on a phone width (checked by the journeys on CI).
The owner merges, runs the test read, then switches the feed on.

**Not included:** alerts for transfers or offices, transfer predictions and power caps (rest of A13), shields on the map,
the 27,000 free gathering tiles, map history, and the KvK opponent page using this data.

**Calls made without asking** (say so if you disagree): punishments are off by default; offices and transfers are open to
everyone who can open the site; maps need sign-in and the location permission; a new map scan stays with the owner; the kingdom page loads transfers and offices
but never a map; the caps and reload ages above; transfers are kept 12 months, not 24, now that every group is stored; the planner counts the highest day.
