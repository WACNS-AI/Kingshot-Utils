# Kingshot Utils

An unofficial fan tool for the mobile game Kingshot. It looks up players, alliances, kingdoms, KvK matchups and
in-game events, and keeps a short history so you can see how things change over time. It is **not affiliated with or
endorsed by Century Games**. All game data comes from the [MightPulse](https://api.mightpulse.com) API.

It is a C# ASP.NET Core MVC app (.NET 10) that stores its settings and history in MySQL 8. The UI is available in
English and Arabic (RTL).

## Setup

Do these once, in this order. Local development and Docker differ only in where the settings go (user-secrets or `.env`, see below).

1. **Generate the master key.** It is base64 of at least 32 random bytes and encrypts everything secret stored in the database (API keys, sign-in secrets). Generate: `openssl rand -base64 32` or PowerShell `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`. Set it as `Secrets:MasterKey` in user-secrets (development) or `SECRETS_MASTER_KEY` in `.env` (Docker). The app refuses to start without it. **Back it up**: if it is lost, stored keys and secrets cannot be read and must be re-entered in admin, and everyone is signed out.
2. **Get a MightPulse API key.** Go to <https://api.mightpulse.com>, sign in with Discord, choose **Create API key** and copy it (shown once). The Mighty tier unlocks the KvK and events data; the site works without it, with those pages limited. Keys now live in admin: open `/admin/keys` and add one (it is tested before saving, stored encrypted and never shown again). You can add several; the site spreads calls across them. If the key pool is empty at startup and `MightPulse:ApiKey` (`MIGHTPULSE_API_KEY`) is set, that key is imported once, then configuration is ignored for keys.
3. **Create the sign-in apps** (all optional, each can be switched on or off). Visitors can sign in with Google, Discord or Facebook. Each needs an app registered with the provider:

   | Provider | Where to create the app |
   |---|---|
   | Google | [Google Cloud console](https://console.cloud.google.com/apis/credentials) → Credentials → OAuth client ID (Web application) |
   | Discord | [Discord developer portal](https://discord.com/developers/applications) → New Application → OAuth2 |
   | Facebook | [Meta for Developers](https://developers.facebook.com/apps) → Create app → Facebook Login |

   Register these redirect URLs with each provider (`/admin/providers` shows them with your real host):

   - `https://<your-host>/signin-google`
   - `https://<your-host>/signin-discord`
   - `https://<your-host>/signin-facebook`

   Then enter each client ID and secret on `/admin/providers` (the secret is stored encrypted and never shown again; a provider stays off until you enable it). Saving applies immediately, with no restart. Optionally, `Authentication:<Provider>:ClientId` and `Authentication:<Provider>:ClientSecret` in configuration are imported (disabled) the first time a provider has no saved row.
4. **Register the privacy URLs** in the Google and Facebook app settings (they ask for them before going live): privacy policy `https://<your-host>/privacy` and data deletion `https://<your-host>/privacy/delete-data`.
5. **Claim the owner account.** Set `Admin:InitialPassword` (`ADMIN_INITIAL_PASSWORD`; at least 10 characters, not a `change-me...` placeholder, or outside Development the app refuses to start). Sign in on the site with a provider, open `/admin`, and enter the owner password once: your account becomes the owner. After that `/admin` opens for your signed-in account. `/admin/login` remains as a break-glass sign-in with the owner password (change it on the admin Password tab; the stored hash then takes over).
6. **Decide who can use what.** In `/admin/access` (Feature access) set each feature to public, signed in, or a plan; create plans on `/admin/plans` and assign them on `/admin/users`. Game data is stored in MySQL and each page shows its "Last update"; `/admin/data` shows what is stored and the refresh log.

## Configuration

| Setting (env var) | Required | Purpose |
|---|---|---|
| `ConnectionStrings__Default` | yes | MySQL connection string (utf8mb4). |
| `ConnectionStrings__ReadOnly` | no | Optional read-only connection used for reads. |
| `Secrets__MasterKey` (`SECRETS_MASTER_KEY`) | yes, every environment | The master key from Setup step 1. |
| `Admin__InitialPassword` | yes | Owner password for claiming the owner account and for `/admin/login`, until you change it in admin. |
| `MightPulse__ApiKey` | no | Imported once into the key pool if the pool is empty. Manage keys in `/admin/keys`. |
| `Authentication__<Provider>__ClientId`, `__ClientSecret` | no | Imported once, disabled, if the provider has no saved row. Manage them in `/admin/providers`. |
| `ForwardedHeaders__KnownProxies__0`, `ForwardedHeaders__KnownNetworks__0` | behind a proxy | See [Reverse proxy](#reverse-proxy). |

Pending SQL migrations are applied automatically at startup.

### Adding a migration

Migrations are `Kingshot-Utils/Data/Migrations/NNNN_slug.sql`, and the runner applies them by their number alone, so a number is
fixed when the change merges. Plans name a migration as `NNNN_slug` and do not reserve numbers.

- Get a hint for the next number: `python scripts/ci/check-migration-numbers.py next --base origin/main --prs` (on Windows use
  `python`; elsewhere `python3`). The merge check decides, so the hint can go stale.
- The `migration-numbers` job in `image.yml` fails a pull request whose number is not above the highest on main, or that
  shares a number with another file. Fix it: merge main, run `renumber --base origin/main`, check the reordered list in
  `MigrationRunnerTests.cs` and the `UPDATE schema_migrations` line it prints (only for a database that already applied the
  moved file, such as `kingshot_test`; never live), then commit.
- Never edit or rename a migration that main already has. The only exceptions are names listed in
  `scripts/ci/migration-numbers-allow.txt`, each with a reason.
- Gaps in the numbers are fine (the check warns, it does not fail). The check runs on pull requests and in the merge queue.

## Local development (Windows, MySQL installed locally)

Create the database and an app user (run as a MySQL admin):

```sql
CREATE DATABASE kingshot CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
CREATE USER 'kingshot'@'localhost' IDENTIFIED BY 'choose-a-password';
GRANT ALL PRIVILEGES ON kingshot.* TO 'kingshot'@'localhost';
```

Store the settings with user-secrets (PowerShell, single quotes so nothing is expanded):

```powershell
dotnet user-secrets set 'ConnectionStrings:Default' 'Server=localhost;Port=3306;Database=kingshot;User ID=kingshot;Password=choose-a-password;CharSet=utf8mb4' --project Kingshot-Utils
dotnet user-secrets set 'MightPulse:ApiKey' 'your-mightpulse-key' --project Kingshot-Utils   # optional: imported once, or add keys in /admin/keys
dotnet user-secrets set 'Admin:InitialPassword' 'a-long-owner-password' --project Kingshot-Utils
dotnet user-secrets set 'Secrets:MasterKey' ([Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))) --project Kingshot-Utils
dotnet run --project Kingshot-Utils
```

Running the tests needs a server-level connection whose user can `CREATE`/`DROP DATABASE` on `kingshot_test_%`. The
migrations run once into a `kingshot_test_tmpl_<hash>` template (rebuilt when a migration changes). Each test gets its
own `kingshot_test_*` database copied from it, and that database is reset and reused by later tests in the same run
(see `Kingshot-Utils.Tests/Infrastructure/TestDatabases.cs`):

```powershell
dotnet user-secrets set 'ConnectionStrings:TestServer' 'Server=localhost;Port=3306;User ID=root;Password=...' --project Kingshot-Utils.Tests
dotnet test
```

## Docker

> **Hosting on AWS with Cloudflare Tunnel** (self-configuring servers in an Auto Scaling Group): see [docs/deploy.md](docs/deploy.md).
Free single-server hosting: [docs/deploy-oracle.md](docs/deploy-oracle.md).

> The Docker files have not been run on the machine they were written on (Docker was not installed there); the
> .NET publish they wrap was verified. Report any problem you hit.

With the bundled MySQL:

```sh
cp .env.example .env     # then edit .env: set all three passwords (left empty on purpose), ADMIN_INITIAL_PASSWORD and SECRETS_MASTER_KEY (`openssl rand -base64 32`; back it up); MIGHTPULSE_API_KEY is optional, you can add keys in `/admin/keys`
docker compose up -d
```

Compose stops with "set in .env" while any of the passwords is empty. The site is on <http://localhost:8080>. Data lives in the named volume `kingshot-mysql`. The `app` service waits for the
`db` healthcheck before starting.

Against an existing MySQL server:

```sh
docker build -t kingshot-utils .
docker run -d -p 8080:8080 \
  -e 'ConnectionStrings__Default=Server=db.example.com;Port=3306;Database=kingshot;User ID=kingshot;Password=...;CharSet=utf8mb4' \
  -e 'Secrets__MasterKey=...' -e 'Admin__InitialPassword=...' \
  kingshot-utils
```

The container runs as a non-root user and listens on 8080 over plain HTTP.

### Reverse proxy

In production the admin and sign-in cookies are `Secure`, so **`/admin` and sign-in only work over HTTPS** (and providers require HTTPS redirect URLs). Put the container behind a TLS
reverse proxy (Caddy, nginx, Traefik, a Cloudflare tunnel, ...) that sends `X-Forwarded-For` and `X-Forwarded-Proto`.

The app reads those headers so the per-IP rate limit and the admin login lockout see the real visitor, but it only
trusts them from proxies you name. **By default only loopback (`127.0.0.1`, `::1`) is trusted**; a proxy anywhere else,
including another container, is ignored until you add it, because trusting everyone would let any client spoof its IP.
Add your proxy with config (or the matching env vars):

```json
"ForwardedHeaders": {
  "KnownProxies":  [ "203.0.113.10" ],
  "KnownNetworks": [ "172.16.0.0/12" ]
}
```

Environment form: `ForwardedHeaders__KnownProxies__0=203.0.113.10`, `ForwardedHeaders__KnownNetworks__0=172.16.0.0/12`.
With compose, set `FORWARDED_NETWORK` in `.env` to the CIDR of the Docker network the proxy shares with `app`.

**Visitor location (Cloudflare).** Admin → Traffic shows each request's country from Cloudflare's `CF-IPCountry`
header. For region and city too, turn on **Cloudflare → Rules → Managed Transforms → "Add visitor location headers"**.
Location headers are only believed on requests that came through a trusted proxy.

## Contributing

Adding a page or a whole feature: see [docs/adding-a-feature.md](docs/adding-a-feature.md) (folder layout, the owner's rules, a checklist).

## Owner tools

All under **Admin** (in the top menu for owners). Every setting below lives on its page.

- **API usage** shows where the MightPulse quota goes: every data call with who asked (visitor, Refresh button, refresh
  on view, home job, crawler, admin), estimated charged calls, calls per hour, and every setting that spends quota:
  - *Refresh on view*: nothing is refreshed unless someone views it. A viewed copy is refreshed in the background when
    older than its popularity allows (popular: 1 h, recently viewed: 6 h, rarely viewed: 72 h, all configurable).
    Waiting players are fetched up to 50 per call (each player counts as one request).
  - *Freshness*: background work accepts a MightPulse-side copy up to 30 minutes old (it still counts as a request);
    only the Refresh button asks for live data.
  - *Home job*: KvK scores every 5 minutes only while a KvK battle day runs, every 6 hours otherwise.
  - *Budgets*: a daily cap for background work, a reserve kept for visitors, and the crawler's own budget.
  - *Bots* get stored data only: they neither trigger refreshes nor fetch anything new (both switchable).
- **Website log** (Data → Website log) lists every request made to MightPulse's public website: address, user agent,
  status code and reason, outcome, who asked, wait for its turn, time taken, size, response headers and the start of
  the response (2,000 characters by default). Reads held back by robots.txt or the per-minute limit are listed too.
  Filter by outcome, status code, step, who asked or text; recording, how long rows are kept (30 days) and the body
  length are set on the page.
- **Crawler** walks kingdoms → their top alliances (≤ 100, the API's board size) → optionally each member's full
  details, to fill name search (weekly by default). It can also re-fetch everything stored once it is older than the
  interval, but that is off by default: refresh on view keeps what people open fresh at a fraction of the calls. It works through a queue in MySQL
  (restarts resume), within a per-day and per-minute call budget, at background priority (the visitors' daily reserve is
  never used). Cost in requests, as the API bills them: 1 per kingdom, 1 per alliance (which also indexes its ~90 members
  by name), 1 per board, 1 per player for details, however many players share a call. Limits belong to the Discord account
  behind the keys: 5,000 requests a day free, 30,000 for Mighty members. "Every kingdom" (≈ 2,600 kingdoms, ~300k requests
  without player details) takes about 10 days per pass with one Mighty account; player details cost ~90 times more, so limit
  them to the alliances that matter. A key of another account goes faster; a second key of the same account does not. If the
  API bills these calls differently than its docs say, the owner corrects it under Quota planner (`quota.cost.players`,
  `quota.cost.alliancefull`).
- **Name search**: the players box takes a governor ID or a name; alliances can be found by name or tag. It searches
  everything stored (by visitors or the crawler), through ngram full-text indexes, so any part of a name matches in any
  script.
- **Traffic**: every request (IP, location, device, OS, browser, bot flag, account, status, timing, referrer), with
  totals, charts, a filterable table and configurable retention (0 = forever).
- **Blocking**: block IP addresses or CIDR ranges (optionally until a date); banned accounts are listed with unban.
- **Audit log**: every admin action and sign-in event with who, from where, what was sent (secrets masked) and the
  outcome. Kept forever by default.

## Backups

While signed in as owner, open `/admin/backup` to download a full SQL dump of the database. **The dump contains the
admin password hash, user accounts and encrypted secrets, so keep it private, and keep the master key somewhere else.** Restore it with the `mysql` client into a database created as utf8mb4.

## Status

- **Phase 1 (done):** foundation. MightPulse client with caching and quota guard, player / alliance / kingdom
  lookup and leaderboards, KvK and events pages, home dashboard, owner admin area (settings, controls, password,
  backup), English and Arabic, Docker packaging.
- **Accounts and stored data (done):** Google, Discord and Facebook sign-in, roles and plans, per-feature access, game data stored in MySQL with a shared refresh rule, an encrypted MightPulse key pool, and the matching admin tabs.
- **Owner tools (done):** data crawler, name search, request log and traffic dashboard, IP blocking, audit log, admin in
  the top menu.
- **Next:** later phases (not started) build on this foundation.
