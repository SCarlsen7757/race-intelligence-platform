# Deploying the platform

How to run the platform on your own server, with collectors on one or more gaming PCs. For running
everything on one computer while developing, see [development.md](development.md). The reasons behind
the setup are in [ADR 0003](decisions/0003-deployment-topology.md) and
[ADR 0004](decisions/0004-shared-code-and-per-game-services.md).

## What runs where

```
Gaming PC (Windows)           Server (Docker)                      Browser
-------------------           ---------------                      -------
RaceRoom
   | shared memory
collector --- upload -------> raceroom-ingest     :5443
          --- live view ----> hub                 :5044 ---------> live view
                              raceroom-read       :5049 ---------> history
                              raceroom-dashboard  :3000 ---------> the page itself
                              raceroom-replay                      stored sessions, played live
                              identity            :5051            admin portal, server only
                              postgres
```

The first four need a public address each if anyone outside your network drives or watches. A Cloudflare
tunnel is included for that.

- `compose.yml` holds what every game shares: `postgres`, `identity` and `hub`.
- `compose.raceroom.yml` holds the services that are RaceRoom's own.
- `.env` says which files are used, and holds the addresses and passwords.
- `compose.raceroom-demo.yml` is only for the [demo server](#a-demo-server).

## Set up the server

You need Docker with Compose, and Git.

```bash
git clone <this repo> race-intelligence
cd race-intelligence
sh deploy/new-env.sh      # creates .env with random passwords
$EDITOR .env              # set the addresses, and the tunnel token
docker compose up -d --build
```

Compose creates the databases, prepares their tables, and then starts the services.

### Addresses

All of these are what a **browser** uses, so they are the public `https://` addresses, without a slash
at the end.

| Setting | Whose address | If it is wrong |
|---|---|---|
| `HUB_ORIGIN` | The live hub | The dashboard opens but never connects |
| `RACEROOM_READ_ORIGIN` | RaceRoom's read API | The history page fails to load |
| `RACEROOM_DASHBOARD_ORIGIN` | RaceRoom's dashboard | Both of the above. The hub and the read API refuse pages from other addresses |

After a change, run `docker compose up -d`. Nothing has to be built again.

### Cloudflare tunnel

Create a tunnel in the Zero Trust dashboard, put its token in `.env`, and add four public hostnames:

| Hostname | Service |
|---|---|
| `race-web.<domain>` | `http://raceroom-dashboard:3000` |
| `race-api.<domain>` | `http://hub:8080` |
| `race-read.<domain>` | `http://raceroom-read:8080` |
| `race-ingest.<domain>` | `http://raceroom-ingest:8080` |

Do not put a Cloudflare Access login in front of `race-ingest` or `race-api`. A collector cannot sign
in there, and its key is the protection. WebSockets work without any setting.

Without a tunnel, leave `COMPOSE_PROFILES` empty in `.env`.

### Add drivers

Nobody can upload until you add them in the admin portal. It answers only on the server itself, because
its login needs HTTPS or localhost. From another computer, open an SSH tunnel and leave it running:

```bash
ssh -L 5051:localhost:5051 <user>@<server>
```

Then open <http://localhost:5051>. The first visit asks for a setup code, which is in the log:

```bash
docker compose logs identity
```

For each driver:

1. Add them, and allow RaceRoom.
2. Create a key and send it to them. It is shown once.
3. If you like, link their RaceRoom account. Sessions driven with another account are then marked.

Their sessions also store the name, RaceRoom id, car and timing of everyone else in the race, also of people who don't
use this. The id is how somebody is recognised after they change their name. It is in the database and in the live view,
but not on the pages of stored sessions. Tell the people you race with, if they would want to know.

If you forget the password, this prints a new one:

```bash
docker compose exec identity dotnet RaceIntelligence.Identity.Api.dll reset-password <name>
```

To open the portal without an SSH tunnel, put a proxy that handles HTTPS on the server. With
[Caddy](https://caddyserver.com) installed there, this is its whole configuration:

```
race-admin.<domain> {
    reverse_proxy localhost:5051
}
```

Keep that address off the internet if you can. It is the one place where keys are issued.

### Update

```bash
git pull
docker compose pull --ignore-buildable
docker compose build --pull
docker compose up -d
```

The first `pull` is for PostgreSQL and `cloudflared`, which are not built here. Without it they stay at the version that
was downloaded first, without security fixes.

Collectors have to be updated too. Until there is a release, server and collectors must come from the
same commit.

`--pull` fetches newer base images. Without it, an old .NET image can fail the build with "Requested
SDK version".

### Convert a database from before 24 December 2026

Since then drivers who race together share a session, and a RaceRoom database from before that has other tables. Until it
is converted, `raceroom-migrate` stops with an error and the new version does not start. Everybody has to stop recording first, and needs the new collector
afterwards.

```bash
git pull
docker compose build --pull
docker compose stop raceroom-ingest raceroom-read raceroom-replay
docker compose exec -T postgres pg_dump -U postgres -Fc raceroom > raceroom-before.dump
docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -U postgres -d raceroom < tools/split-sessions.sql
docker compose up -d
```

Every session, lap and sample stays, and old links still work. The script changes everything or nothing, so after an
error the old version can be started again. It takes seconds, because the telemetry itself is not touched.

Sessions that are already stored stay apart, also when two of them were the same race. There is nothing in them to
compare.

A database from after that converts by itself when the new version starts. Make a backup first with the `pg_dump` line above.

Until 25 December 2026 cars could be stored without the id of their driver. `raceroom-migrate` then stops, changes nothing
and says how many there are, because it can't know whether a player or the computer drove them. This lists their
sessions. If you don't need them, start over with empty databases as below.

```bash
docker compose exec -T postgres psql -U postgres -d raceroom -c "SELECT s.started_at, count(*) AS cars FROM sessions s JOIN session_entries e ON e.session_id = s.id WHERE NOT EXISTS (SELECT FROM recordings r JOIN drivers d ON d.id = r.driver_id WHERE r.session_id = e.session_id AND r.entry_number = e.entry_number AND d.sim_driver_id IS NOT NULL) GROUP BY s.id ORDER BY 1"
```

### Turn on replays

An `.env` made before 24 December 2026 has no key for them. Everything else works, but stored sessions
have no Replay button. Add a key, which can be any 48 random letters and digits, and start again:

```bash
echo "RACEROOM_REPLAY_KEY=$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')" >> .env
docker compose up -d
```

Anyone who can open the dashboard can start a replay, pause it and change its speed. Two can play at the
same time.

### Start over with empty databases

There is no release yet, so a change to the tables is made in the existing migration, and an existing
database does not get it. Pull requests say when that happens. This **permanently deletes** every
stored session, driver, key and admin login:

```bash
docker compose down --volumes
docker compose up -d --build
```

### Moving from `compose.test.yml`

That file is gone. Its containers use the same ports, so stop them first. This also **permanently
deletes** their database:

```bash
docker compose -p race-intelligence-test down --volumes
```

Then rename the old `.env`, because the script does not replace one that exists:

```bash
mv .env old.env
sh deploy/new-env.sh
```

Copy the tunnel token and the addresses from `old.env`, and start with `docker compose up -d --build`.
Last, change the four services in the Cloudflare tunnel to the names [above](#cloudflare-tunnel).

## A demo server

A second server with simulated races, for showing the project to others or trying a new version. It has
three stored weekends on three made-up tracks, and a weekend that is always running with two drivers in it.

```bash
sh deploy/demo.sh
```

Then open <http://localhost:3300>. The stored races take about four minutes the first time, and 1.7 GB. If
there is no live race, wait a little: there are about two minutes between two weekends.

It has its own containers, database, passwords and ports, so it can run next to a real server, on the same
computer, without touching it. It needs Docker Compose 2.24.4 or later. It uses the ports 3300, 5344 and 5349, has no tunnel and no admin portal, and
nobody else can upload to it. The live races are only shown and never stored, so it does not grow.

To open it from another computer, replace `localhost` in the three addresses in `.env.demo` with the
server's name or address, and run the script again. The cars, the two drivers and the length of the races are in
that file too.

| | |
|---|---|
| Update it after `git pull` | `sh deploy/demo.sh pull --ignore-buildable`, `sh deploy/demo.sh build --pull`, then `sh deploy/demo.sh` |
| Stop it | `sh deploy/demo.sh stop` |
| Follow the simulated drivers | `sh deploy/demo.sh logs --follow raceroom-demo-driver-1 raceroom-demo-driver-2` |
| Remove it with everything in it | `sh deploy/demo.sh down --volumes` |

The history is made once. To make it again, for example after a change to the tables or the simulator, remove
everything and start again.

## Database logins

Every database has its own, and none of them can open another one:

| Login | Used by | Can |
|---|---|---|
| `raceroom_owner` | The migrations | Change tables |
| `raceroom_writer` | `raceroom-ingest` | Add and change rows. Delete only what is left over when two sessions become one, never telemetry or a recording |
| `raceroom_reader` | `raceroom-read`, `raceroom-replay` | Only read |
| `identity_owner`, `identity_writer` | The identity service | The same, but the writer may delete |

To change one of these passwords, edit `.env` and run `docker compose up -d`. The administrator's
password, `POSTGRES_PASSWORD`, is fixed once the database exists.

To look at the data yourself:

```bash
docker compose exec postgres psql -U postgres raceroom
```

---

## Gaming PC: the collector

Publish it once:

```powershell
dotnet publish src/RaceIntelligence.Collector.RaceRoom -c Release -o C:\race-collector
```

Then run it with the server's addresses. Use the **published exe**, not `dotnet run`:
`Properties/launchSettings.json` forces `DOTNET_ENVIRONMENT=Development`, which would load the
committed development settings instead of the server's real ones.

On the same LAN as the server:

```powershell
$env:Collector__Ingest__BaseUrl = "http://<server-lan-ip>:5443/"
$env:Collector__Ingest__ApiKey  = "<your key from the admin portal>"
$env:Collector__Live__BaseUrl   = "http://<server-lan-ip>:5044/"
$env:Collector__Live__ApiKey    = "<the same key>"

C:\race-collector\RaceIntelligence.Collector.RaceRoom.exe --live
```

### A collector on another network

Same executable, public addresses instead of LAN ones:

```powershell
$env:Collector__Ingest__BaseUrl = "https://race-ingest.<domain>/"
$env:Collector__Ingest__ApiKey  = "<this driver's own key>"
$env:Collector__Live__BaseUrl   = "https://race-api.<domain>/"
$env:Collector__Live__ApiKey    = "<the same key>"

C:\race-collector\RaceIntelligence.Collector.RaceRoom.exe --live
```

Three things differ, and each has bitten somebody:

- **Each driver gets their own key**, for uploading and publishing alike. Revoking it in the portal stops
  that driver within a minute and leaves everyone else uploading.
- **`Collector__Live__BaseUrl` must be a real, reachable address.** The socket scheme is derived
  from it, so `https://` gives `wss://` and `http://` silently gives `ws://`. Unlike the ingest URL
  it cannot be a service-discovery name: the collector dials the hub with a `ClientWebSocket`,
  which never passes through the `HttpClient` that resolves those names.
- **`https://`, not `http://`.** The key is sent on every request, so its confidentiality is
  the transport's. Over plaintext across the internet it is worth nothing.

Both base URLs **must end in a trailing slash**. They are `[ServiceUrl]`-validated and the collector
refuses to start without it, because the relative request paths would otherwise replace the last
segment rather than append to it.

`--live` is required: live publishing is off in the shipped defaults, so without it the collector
archives but the dashboard stays empty.

### What it does when things go wrong

Worth knowing before a race rather than during one.

| | Behaviour |
|---|---|
| **RaceRoom not running** | Logs it and polls every 2 seconds. Starting the game is picked up within about 2 seconds. Not an error. |
| **Ingest API down** | The archive worker holds the current write and retries outages with delays from 1 to 30 seconds until recovery or shutdown. Later events queue in capture order. A permanent rejection or a sixth HTTP 500 from the HTTP retry policy logs an error and skips the write. A failed registration at that point skips the whole session. |
| **Identity service down** | Collectors the server has seen since it started carry on. Others wait and keep their data, as when the ingest API is down. |
| **Key revoked** | Uploading and the live view stop within a minute. What the collector still had queued for that session is dropped. |
| **Live hub down** | Reconnects with 1s to 30s backoff, logging "Archiving is unaffected." |
| **Buffer full** | The default `DropWrite` keeps polling. At 20,000 queued items it drops incoming samples and slow channel updates, counts failed writes and logs warnings. It reserves 64 more slots for session and lap events. Set `Collector:Ingest:BufferFullMode` to `Wait` to pause polling when full. This also pauses live updates. |
| **The collector itself crashes** | It prints a stack trace and exits. There is no supervision and no auto-restart, deliberately: a wedged process retrying during a race is worse than a stopped one you debug afterwards. |

**It cannot steal focus from the game.** It is a console worker with no UI framework of any kind — no
window, dialog or message box exists anywhere in it. Start it before RaceRoom, or minimized, so its
console window never appears on top.

**Logs.** It writes to the console and to `logs/collector-<date>.log` next to the exe, rolling daily
and keeping 14 files. The file matters here: a collector started before a race and left alone would
otherwise lose every warning to a console window nobody is watching.

---

## Check that it works

```bash
curl http://<server>:5044/api/v1/live/rooms   # {"type":"roomList","rooms":[]} until someone drives
docker compose ps -a                          # the -database and -migrate services show Exited (0)
docker compose logs -f hub
```

Then start a collector while RaceRoom is closed. The hub's log should show it connecting, with the
driver's name. That tells you the server, the key and the network are fine before the game is involved.

Try this once before a race: stop `raceroom-ingest` during a session and see that the dashboard carries
on. Then restart the hub and see that the collector and the browser both come back by themselves.
