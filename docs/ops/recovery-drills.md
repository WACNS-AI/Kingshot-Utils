# Recovery drills

Records of the two rehearsals that prove the way back works: restoring the newest off-site backup, and rolling the
site back to an earlier image. How to run them is in [deploy.md](../deploy.md#roll-back-oracle-server). Add a new entry
at the top after each drill.

## Restore drill

Run `sudo /opt/kingshot/restore-drill.sh` on the server and paste the block it prints.

```
== restore drill <UTC date and time>
backup: <name> (<size> bytes, <age> old)
load seconds: <n>
row counts: <table>=<n> ...
newest migration: <version> <name>
result: ok | failed
```

Notes (what looked wrong, what changed afterwards):

### 2026-11-29

```
== restore drill 2026-11-29T07:40:48Z
backup: kingshot-20261129-0330.sql.gz (5475702 bytes, 4 h old)
load seconds: 12
row counts: users=1 search_players=9077 search_alliances=247 gift_codes=27 schema_migrations=44
newest migration: 44 kvk_matchups
result: ok
```

Notes: the first drill. The data is small because the owner wiped the live database and started from zero in late
November 2026 (the old data was 16 GB and more). Rerun monthly: the load time grows with the data. The mysql "password
on the command line" warnings are expected (the password is passed inside the container, as backup.sh does).

## Guard rails rehearsal

Run it as described in [deploy-oracle.md](../deploy-oracle.md#rehearsal-owner-at-a-quiet-hour). Paste the output of the
checks that matter.

- Date (UTC):
- Health status before the freeze (`healthy` expected):
- Memory limits seen in `docker stats` (app, db, cloudflared):
- Freeze time (UTC) and restart time (from `/var/log/kingshot-heal.log`):
- `/healthz` after the restart (`"db":"ok"` expected):
- Issues:

## Rollback rehearsal

- Date:
- From tag:
- To tag:
- Readiness seconds (the "ready: commit X after N s" line of the deploy job):
- Issues:
