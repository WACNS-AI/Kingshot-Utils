# Kingshot Utils

An unofficial fan tool for the mobile game Kingshot. It looks up players, alliances, kingdoms, KvK matchups and
in-game events, and keeps a short history so you can see how things change over time. It is **not affiliated with or
endorsed by Century Games**. All game data comes from the [MightPulse](https://api.mightpulse.com) API.

It is a C# ASP.NET Core MVC app (.NET 10) that stores its settings and history in MySQL 8. The UI is available in
English and Arabic (RTL).

## Getting a MightPulse API key

1. Go to <https://api.mightpulse.com> and sign in with Discord.
2. Choose **Create API key** and copy the key (you only see it once).
3. The Mighty tier unlocks the KvK and events data; the site still works without it, with those pages limited.

The key is sent as a bearer token and is never rendered, logged or stored in the database.

## Configuration

| Setting (env var) | Required | Purpose |
|---|---|---|
| `ConnectionStrings__Default` | yes | MySQL connection string (utf8mb4). |
| `ConnectionStrings__ReadOnly` | no | Optional read-only connection used for reads. |
| `MightPulse__ApiKey` | yes, for live data | Your MightPulse key. |
| `Admin__InitialPassword` | yes | Owner password for `/admin` until you change it there. Once you set one in the admin page, the stored hash takes over. At least 10 characters and not a `change-me…` placeholder: outside Development the app refuses to start otherwise (Development only logs a warning). |
| `Secrets__MasterKey` | yes, every environment | Base64 of at least 32 bytes. Encrypts the Data Protection key ring, which protects stored API keys and OAuth secrets, so a database dump alone decrypts nothing. Generate: `openssl rand -base64 32` or PowerShell `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`. Keep a backup: if it is lost, stored keys cannot be read and must be re-entered in admin (everyone is also signed out). The app refuses to start without it. |
| `ForwardedHeaders__KnownProxies__0`, `ForwardedHeaders__KnownNetworks__0` | behind a proxy | See [Reverse proxy](#reverse-proxy). |

Pending SQL migrations are applied automatically at startup.

## Sign-in providers

Visitors can sign in with Google, Discord or Facebook. Each needs an app registered with the provider; the owner then enters its credentials on `/admin/providers` (client ID and secret are stored encrypted, the secret is never shown again, and a provider stays off until you enable it).

| Provider | Where to create the app |
|---|---|
| Google | [Google Cloud console](https://console.cloud.google.com/apis/credentials) → Credentials → OAuth client ID (Web application) |
| Discord | [Discord developer portal](https://discord.com/developers/applications) → New Application → OAuth2 |
| Facebook | [Meta for Developers](https://developers.facebook.com/apps) → Create app → Facebook Login |

Register these redirect URLs with each provider (the admin page shows them with your real host):

- `https://<your-host>/signin-google`
- `https://<your-host>/signin-discord`
- `https://<your-host>/signin-facebook`

Credentials saved on the admin page apply immediately, with no restart. Optionally, `Authentication:<Provider>:ClientId` and `Authentication:<Provider>:ClientSecret` in configuration are imported (disabled) the first time a provider has no saved row.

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
dotnet user-secrets set 'MightPulse:ApiKey' 'your-mightpulse-key' --project Kingshot-Utils
dotnet user-secrets set 'Admin:InitialPassword' 'a-long-owner-password' --project Kingshot-Utils
dotnet user-secrets set 'Secrets:MasterKey' ([Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))) --project Kingshot-Utils
dotnet run --project Kingshot-Utils
```

Running the tests needs a server-level connection whose user can `CREATE`/`DROP DATABASE`; each test run creates and
drops its own `kingshot_test_<guid>` database:

```powershell
dotnet user-secrets set 'ConnectionStrings:TestServer' 'Server=localhost;Port=3306;User ID=root;Password=...' --project Kingshot-Utils.Tests
dotnet test
```

## Docker

> The Docker files have not been run on the machine they were written on (Docker was not installed there); the
> .NET publish they wrap was verified. Report any problem you hit.

With the bundled MySQL:

```sh
cp .env.example .env     # then edit .env: set all three passwords (left empty on purpose), MIGHTPULSE_API_KEY, SECRETS_MASTER_KEY (`openssl rand -base64 32`; back it up)
docker compose up -d
```

Compose stops with "set in .env" while any of the passwords is empty. The site is on <http://localhost:8080>. Data lives in the named volume `kingshot-mysql`. The `app` service waits for the
`db` healthcheck before starting.

Against an existing MySQL server:

```sh
docker build -t kingshot-utils .
docker run -d -p 8080:8080 \
  -e 'ConnectionStrings__Default=Server=db.example.com;Port=3306;Database=kingshot;User ID=kingshot;Password=...;CharSet=utf8mb4' \
  -e 'MightPulse__ApiKey=...' -e 'Admin__InitialPassword=...' \
  kingshot-utils
```

The container runs as a non-root user and listens on 8080 over plain HTTP.

### Reverse proxy

In production the admin cookie is `Secure`, so **`/admin` only works over HTTPS**. Put the container behind a TLS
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

## Backups

While signed in as owner, open `/admin/backup` to download a full SQL dump of the database. **The dump contains the
admin password hash, so keep it private.** Restore it with the `mysql` client into a database created as utf8mb4.

## Status

- **Phase 1 (done):** foundation. MightPulse client with caching and quota guard, player / alliance / kingdom
  lookup and leaderboards, KvK and events pages, home dashboard, owner admin area (settings, controls, password,
  backup), English and Arabic, Docker packaging.
- **Next:** later phases (not started) build on this foundation.
