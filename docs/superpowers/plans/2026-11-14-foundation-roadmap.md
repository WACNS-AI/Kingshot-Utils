# Foundation roadmap (2026-11-14)

> Superseded for order by `docs/superpowers/specs/2026-11-15-pipeline-design.md`; items 2–5 are now built just before the feature that needs them.

Foundation pieces taken from `wapi.remoteapps.com` (backend) and `web.remoteapps.com` (frontend), built before History. Each line is its own plan, worktree and pull request, and leaves the site working. A plan is written when its turn comes, so it reads the code as the earlier ones left it.

1. **Diagnostics and code quality**: `2026-11-14-diagnostics-and-code-quality.md` (editorconfig, analyzers, CSharpier hook, error log, database log, tracing, admin Errors/Logs/Trace pages, tap to copy, loading placeholders).
1b. **Deployment** (done next, at the owner's request): `2026-11-14-deployment.md`, AWS Auto Scaling Group + Cloudflare Tunnel, with job leadership and a shared login throttle.
2. **Image rendering**: SkiaSharp + HarfBuzz share cards for player, alliance, kingdom and KvK links (`og:image`), Arabic shaped correctly.
3. **Live updates**: SignalR hub with automatic reconnect; KvK scores pushed to open pages instead of 5-minute full reloads; the base for the merge planner's live editing (spec §7.12).
4. **Notifications**: installable web app (manifest and service worker), opt-in per topic only after the reader taps "Notify me", OneSignal web push first, a daily send cap; email and SMS channels pluggable later. Off until the owner adds OneSignal keys in admin.
5. **File storage**: S3-compatible storage (AWS S3 or Cloudflare R2) behind an interface, for uploads such as Bear Hunt screenshots. Off until the owner adds a bucket in admin.

Then **History**: `2026-11-14-history.md` (migration `0021`).
