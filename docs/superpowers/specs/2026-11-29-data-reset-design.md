# Data reset and a stoppable, parallel search rebuild — design

## Why

The owner wiped the live database by hand to start from zero, because the collected data had grown to 16 GB and more.
They want to do that from Admin: choose what to clear, keep members and their subscriptions, and optionally do a full
factory reset. Rebuilding the search index on a big database can take all night, so it must be stoppable and faster.

## Owner decisions (2026-11-29)

- **"All" (option A)** clears every data group but keeps site setup **and members with their subscriptions**.
- **Factory reset (option B)** is a separate, harder-to-reach action that clears everything.
- Search rebuild: a **Stop** button and **parallel** workers.
- Everything is configurable in admin; nothing self-pauses (existing project rules).

## Groups (Claude's calls, from reading the migrations and code)

| Group | Tables | In "All" |
|---|---|---|
| Game data | `stored_resources`, `refresh_log`, `resource_views`, `crawl_queue`, `crawl_state`, `crawl_calls`, `search_players`, `search_alliances`, `player_snapshots`, `alliance_snapshots`, `kingdom_snapshots`, `alliance_roster_days`, `alliance_roster_complete`, `kvk_matchups`, `images` (cached game images) | yes |
| Logs | `request_log`, `error_log`, `app_log`, `audit_log`, `api_calls`, `site_requests`, `login_failures` | yes |
| Gift codes | `gift_codes`, `gift_code_runs`, `gift_code_redemptions`, plus a reset of `gift_redeem_state` to its seed row | yes |
| Events | `events`, `event_signups`, `event_lineup_slots`, `bear_hunts`, `bear_hunt_entries` | yes |
| **Kept by "All"** | Members: `users`, `user_logins`, `user_roles`, `user_plans`, `governor_links`, `governor_claims`, `advisor_accounts`, `watchlist`, `gift_code_players` (auto-redeem sign-ups count as a subscription). Setup: `site_settings`, `admin_credentials`, `api_keys`, `api_key_accounts`, `auth_providers`, `data_protection_keys`, `feature_access`, `app_flags`, `ip_blocks`, `roles`, `plans`, `gift_code_sources`, `event_types`. Privacy: `player_removals`, `player_removal_requests`. | — |

- **Claude's call:** player removal requests are kept **even by a factory reset**. Wiping them would let the crawler
  bring removed players back, and that's a privacy promise. Everything else goes in B.
- **Seeded rows:** a cleared table that a migration seeds (`search_rebuild_state` id 1, `gift_redeem_state`) gets its
  seed row back in the same operation. Other seeded tables are in the kept set.
- **Search state:** game data also resets `search_rebuild_state` to `Idle`.

## Behaviour

### Admin → Data → "Start from zero" page (owner only)

- One tick box per group, plus **All** (ticks the four groups).
- Each group shows its current row count, or table size in MB from `information_schema`, which is cheap.
- To confirm, the owner types `DELETE`. The server checks it, case-sensitive.
- The wipe runs in the background, one table at a time, with progress on the page. It uses
  `SET FOREIGN_KEY_CHECKS=0; TRUNCATE …` on one connection, which is fast whatever the size, then reseeds.
- It refuses to start while a search rebuild is running, and a rebuild cannot start while a wipe is running.
- When it's done, one audit-log line records who cleared which groups, written after the wipe so clearing Logs keeps
  that line.

### Factory reset (option B)

- It sits in its own folded "Danger" section on the same page, and the owner must type `FACTORY RESET`.
- It drops every table except `player_removals` and `player_removal_requests`, and deletes every `schema_migrations`
  row except `0021_player_removals`.
  - This works because those two tables come only from migration 0021 and have no foreign keys.
  - The builder confirms that `MigrationRunner` applies each missing migration in order and skips one already
    recorded. If it does not, fall back to dropping those two tables as well and say so on the page.
- The app then stops itself (`IHostApplicationLifetime.StopApplication`). The container's `restart: unless-stopped`
  starts it again, migrations rebuild a fresh database, and the owner signs in with the `Admin__InitialPassword`
  break-glass login.
- The page says all of this before the owner confirms.

### Search rebuild

- **Stop.** A Stop button on the crawler admin page sets `stop_requested` on `search_rebuild_state`, so it works
  from any node.
  - Workers check it between batches and finish in a new `Stopped` state with the processed count.
  - A second Start begins from the start (no resume).
- **Parallel workers.**
  - One reader pages `stored_resources` in key order, as today, into a bounded channel.
  - `SearchRebuildWorkers` workers (a new admin setting, default 4, range 1–16) index copies from it, each with its
    own DB calls.
  - Progress is the shared count; the order of indexing does not matter, because each copy upserts its own rows.
- **Rate and ETA.** The status shows copies per minute and an estimated finish time, from processed, total and
  elapsed.

## Non-goals

- Resuming a stopped rebuild from where it stopped.
- Backups from the app. Backups run on the host; the page reminds the owner that the nightly backup exists and when
  the drill was last run is in `docs/ops/recovery-drills.md`.

## Left to the builder

- Exact view layout (current admin style; batches 9–12 restyle admin later).
- Whether `IndexAsync` needs any change to be safe to run concurrently. The builder checks for shared mutable state
  and per-call transactions.
