# HomeGuard

Home equipment, warranty and service tracker.  
Blazor WASM PWA · ASP.NET Core · SQLite · Podman

---

## Getting started

### 1. Prerequisites

- .NET 10 SDK
- Node is NOT required — all JS is loaded from CDN or bundled as static files

### 2. VAPID keys (Web Push)

Generate once and put in `appsettings.Development.json` (never commit to git):

```bash
dotnet tool install -g webpush-keygen
webpush-keygen
```

```json
{
  "WebPush": {
    "VapidPublicKey":  "your_public_key",
    "VapidPrivateKey": "your_private_key",
    "VapidSubject":    "mailto:you@example.com"
  }
}
```

### 3. Database migration

```bash
# From solution root:
dotnet ef migrations add InitialCreate \
  --project src/HomeGuard.Infrastructure \
  --startup-project src/HomeGuard.Api

dotnet ef database update \
  --project src/HomeGuard.Infrastructure \
  --startup-project src/HomeGuard.Api
```

The database is created automatically on first run via `MigrateAsync()` in `Program.cs`,
so this step is optional for development.

### 4. Run (development)

```bash
cd src/HomeGuard.Api
dotnet run
# or, for hot reload:
dotnet watch
```

Open **`https://127.0.0.1:5500`** — not `localhost`. `HomeGuard.Api` hosts both the API
and the compiled Blazor WASM client in one process (the Client project is a
`ProjectReference`; its build output lands in `wwwroot`), so this is the only thing you
need to run. `appsettings.Development.json` pins `Fido2:ServerDomain` to `127.0.0.1`,
and browsers treat `localhost`/`127.0.0.1` as different WebAuthn RP IDs — passkey login
(and, until the origin is right, the API itself) silently breaks on the wrong host.

Accept the browser's self-signed-certificate warning; Kestrel's dev cert isn't trusted
by default, which is expected.

**Optional split setup** — the Client project's own dev server, for faster Blazor
iteration without restarting the Api process:
```bash
cd src/HomeGuard.Client
dotnet run   # http://127.0.0.1:5555; ApiBaseAddress already points at https://127.0.0.1:5500
```
Both origins are already in `Cors:Origins` for this reason. Not needed for normal work —
the single-process flow above is simpler and is what's actually exercised day to day.

### 5. Run with Podman (production)

The stack lives in `infra/` and has three pieces: **Caddy** (TLS, ports 80/443),
**homeguard** (the app; SQLite in a volume) and an optional **odometer-ingestor**. The
image is built from `infra/Containerfile` with the repo root as the build context,
filtered by `.containerignore` (so host `bin/`/`obj/`, `.git`, dev databases and
`infra/.env` never reach the builder).

**Why Caddy is part of the stack.** Passkeys (WebAuthn), the service worker (PWA
install) and Web Push only work in a *secure context*: HTTPS, or `localhost`. A phone
opening `http://192.168.1.100:8080` gets none of them, so nobody could sign in. A
WebAuthn RP ID is also meant to be a domain name rather than an IP. The app is therefore
always opened as `https://<SERVER_DOMAIN>`, through Caddy.

**Prerequisites**

- `podman` and `podman-compose`. The optional ingestor uses compose *profiles*, which
  older podman-compose releases ignore (the service would then start every time) —
  check `podman-compose --version` (profile support landed around 1.0.6).
- A **hostname** for the server that resolves on every device: an entry in the router's
  DNS / Pi-hole, or in each device's hosts file (`homeguard.lan` or
  `homeguard.home.arpa`; avoid `.local` — mDNS is unreliable on Android).
- Ports 80/443. Rootless Podman can't bind below 1024 by default:
  ```bash
  echo 'net.ipv4.ip_unprivileged_port_start=80' | sudo tee /etc/sysctl.d/99-unprivileged-ports.conf
  sudo sysctl --system
  ```
  (Alternatively run rootful, or publish Caddy on other ports and put the port into the
  origin: `https://<SERVER_DOMAIN>:8443`.)

**First start**

```bash
cd infra
cp .env.example .env      # set SERVER_DOMAIN, HOMEGUARD_API_KEY (openssl rand -hex 32), VAPID keys
podman-compose up -d --build
```

`infra/.env` holds secrets and is git-ignored; only `.env.example` is tracked.

**Trust Caddy's root certificate on every device (once).** Caddy signs the HTTPS
certificate with its own CA, so browsers warn until that CA is trusted:

```bash
podman cp homeguard-caddy:/data/caddy/pki/authorities/local/root.crt ./homeguard-root.crt
```

- iOS/iPadOS: send the file to the device, install the profile (Settings → *Profile
  Downloaded*), then Settings → General → About → *Certificate Trust Settings* → enable
  full trust for it.
- Android: Settings → Security → *Install a certificate* → CA certificate (menu names
  vary by vendor).
- Desktop: import into the OS trust store; Firefox keeps its own store.

Then open `https://<SERVER_DOMAIN>` and register a passkey — the first registered user
becomes the owner.

**Optional: odometer ingestor** (VW EU Data Act portal, Cupra). Off by default: without
the `EUDA_*` values in `.env` it exits immediately, and a restart policy would loop it.
Fill in `.env` (see `tools/euda-ingestor/README.md`), then:

```bash
podman-compose --profile euda up -d
```

**Volumes**

| Volume | Holds | Note |
|---|---|---|
| `homeguard-data` | SQLite database and the Data Protection key ring (`keys/`) | Back it up. The keys are not encrypted at rest — treat the volume as secret. |
| `homeguard-blobs` | local blob fallback | |
| `homeguard-logs` | Serilog files (`/app/logs`) | `podman exec homeguard ls /app/logs` |
| `caddy-data` | Caddy's root CA and issued certificates | Don't delete: a new CA means installing the certificate on every device again. |
| `caddy-config` | Caddy's autosaved config | |
| `euda-ingestor-state` | ingestor progress | profile `euda` only |

**Updating.** `git pull && cd infra && podman-compose up -d --build`. Migrations run on
startup. Signed-in users stay signed in: the cookie key ring is in `homeguard-data`
(`DataProtection__KeysPath`, set in the image), not in the container's writable layer.

**Start on boot.** `restart: unless-stopped` alone does not start containers after a
reboot under Podman. For rootless, enable lingering and the restart unit:

```bash
loginctl enable-linger "$USER"
systemctl --user enable --now podman-restart.service
```

If the containers don't come back after a reboot, change `unless-stopped` to `always`
in `podman-compose.yml` — older `podman-restart.service` versions only pick up `always`.

**Changing `SERVER_DOMAIN` later (or moving from the old IP-based setup).** A passkey is
bound to the RP ID, which is `SERVER_DOMAIN`; after it changes, existing passkeys are no
longer offered. Back up `homeguard-data` before switching, and expect to register again.

**Port 8080.** Still published, plain HTTP, for iCal subscribers (the feed is anonymous
by design). You can't sign in over it. To expose only Caddy, change the mapping to
`"127.0.0.1:8080:8080"` or remove `ports` from the `homeguard` service.

**Logs.** `podman logs homeguard`, `podman logs homeguard-caddy`.

### 6. Manual / LAN deployment (without Podman)

For testing on another machine on the LAN (a phone, a home server) without setting up a
full build toolchain there.

**Preferred: single-file publish scripts.** `src/HomeGuard.Api/publish-win.bat` and
`publish-linux.bat` each run a self-contained, single-file `dotnet publish` for their
platform (`win-x64` / `linux-x64` — the only two targets in use; add another script if a
third ever is) into `bin\publish-win` / `bin\publish-linux`:

```bat
dotnet publish . -c Release -r <win-x64|linux-x64> --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -o bin\publish-<win|linux>
```

`-r <rid>` matters beyond picking the target: a RID-less publish bundles a `runtimes/`
folder with precompiled native SQLite binaries for every platform SQLitePCLRaw ships
(around 30 of them) since it doesn't know in advance what it'll run on; naming one
platform trims that to just the one needed. `--self-contained true` means the target
machine needs nothing pre-installed — no separate .NET runtime. `wwwroot`,
`appsettings*.json`, and the matching run script (below) are **not** bundled into the
single file — single-file only ever packs the managed assemblies; content stays on disk
next to the executable, same as any other publish.

The matching `run-dev.bat` / `run-dev.sh` rides along automatically (wired into
`HomeGuard.Api.csproj` by `RuntimeIdentifier`, win-only or linux-only so the wrong one
never ends up next to a binary that can't use it) — sets `ASPNETCORE_ENVIRONMENT=
Development` and starts the exe. That environment variable is for local/manual test
runs; **don't** use it for an actual always-on LAN deployment — `appsettings.
Development.json` pins `Fido2:ServerDomain` to `127.0.0.1` and a stale `Cors:Origins`
list, which will fight the LAN-IP config below exactly like it did during local dev
(see §4). On Linux, `chmod +x HomeGuard.Api run-dev.sh` once after copying — the
executable bit doesn't survive a Windows-to-Linux file copy.

**Fallback: plain publish**, if the scripts don't fit (a third platform, no interest in
single-file):

```bash
dotnet publish src/HomeGuard.Api -c Release -o ./publish
```

Copy `./publish` — **not** `bin/Debug/...`. A plain `dotnet build` never bundles the
compiled Blazor client into `wwwroot`; only `publish` does, so a raw Debug-build copy
serves nothing (blank page on `http`, 404 on every route over `https`).

Either way, in the copied `appsettings.json`, matching `.env.example`'s documented
pattern:
```json
{
  "Kestrel": { "Endpoints": { "Http": { "Url": "http://0.0.0.0:8080" } } },
  "Fido2": {
    "ServerDomain": "192.168.1.100",
    "Origins": ["http://192.168.1.100:8080"]
  }
}
```
`ServerDomain` is the bare host, `Origins` the full URL — both must exactly match what's
typed in the browser, or passkey login refuses the ceremony. And Kestrel must actually
bind to `0.0.0.0` (or the machine's LAN address) instead of its loopback-only default —
without an explicit `Kestrel:Endpoints` (or `ASPNETCORE_URLS`), nothing on the LAN can
reach the app regardless of firewall rules.

HTTPS redirection and HSTS only activate when an `Https` endpoint is actually configured
here — an HTTP-only LAN deployment stays HTTP-only instead of redirecting to a port
nothing is listening on.

> **Passkeys need a secure context.** A plain-HTTP LAN-IP setup like the one above serves
> the API and the iCal feed, but signing in from another device will not work: browsers
> only treat HTTPS and `localhost`/`127.0.0.1` as secure (the dev setup in §4 works for
> that reason), and the service worker and Web Push need the same. For anything beyond
> poking the API, put TLS in front — see §5; `infra/Caddyfile` works without containers
> too (point `reverse_proxy` at `localhost:8080`).

---

## Project structure

```
src/
  HomeGuard.Domain/           Entity model, value objects, enums
  HomeGuard.Application/      Services, repository interfaces, sync protocol
  HomeGuard.Infrastructure/   EF Core, SQLite, Google Calendar, WebDAV, WebPush
  HomeGuard.Api/              ASP.NET Core Minimal API, background services
  HomeGuard.Diagnostics/      Api server startup diagnostics code
  HomeGuard.Client/           Blazor WASM PWA
  HomeGuard.Common/           DTOs shared between Api and Client (formerly Common)
tests/
  HomeGuard.Tests.Unit/
  HomeGuard.Tests.Integration/
infra/
  Containerfile               Multi-stage build of HomeGuard.Api (publish embeds the WASM client)
  podman-compose.yml          caddy + homeguard (+ odometer-ingestor, profile `euda`)
  Caddyfile                   TLS termination, reverse proxy to homeguard:8080
  .env.example                Template for infra/.env (git-ignored)
  PODMAN-HANDOFF.md           Deployment status, open items, how to verify
.containerignore              Build-context filter (the context is the repo root)
```

## iCal feed

Family Wall and NextCloud can subscribe to:
```
http://your-server:8080/api/calendar/<token>/feed.ics
```
`<token>` is `Calendar:FeedToken` (`CALENDAR_FEED_TOKEN` in `infra/.env`). The feed shows amounts and
contract numbers, so without a token it is off. Settings shows the full address.

The feed is refreshed every 6 hours and contains all active warranties and upcoming service dates.

With Podman (§5) that URL keeps working while port 8080 is published. The HTTPS address
`https://<SERVER_DOMAIN>/api/calendar/<token>/feed.ics` also works, but the subscribing client has
to trust Caddy's root certificate.

## License

MIT
