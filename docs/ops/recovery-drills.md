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

## Rollback rehearsal

- Date:
- From tag:
- To tag:
- Readiness seconds (the "ready: commit X after N s" line of the deploy job):
- Issues:
