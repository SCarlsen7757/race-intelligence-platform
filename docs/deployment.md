# Deploying the platform

How to run the platform on your own server, with collectors on one or more gaming PCs. For running
everything on one computer while developing, see [development.md](development.md). The reasons behind
the setup are in [ADR 0003](decisions/0003-deployment-topology.md),
[ADR 0004](decisions/0004-shared-code-and-per-game-services.md), [ADR 0007](decisions/0007-one-address.md) and
[ADR 0009](decisions/0009-several-hubs.md).

## What runs where

```
Gaming PC (Windows)          Server (Docker)                                  Browser
-------------------          ---------------                                  -------
RaceRoom                     gateway :8080
   | shared memory             /                  gateway ------------------> the list of simulators
   |                           /raceroom/         raceroom-dashboard -------> the page itself
   |                           /raceroom/api/     raceroom-read ------------> stored sessions
collector --- upload ------->  /raceroom/ingest/  raceroom-ingest
          --- live view ---->  /live/             hub (two of them) --------> live view
                               /admin/            identity -----------------> admin portal

                             raceroom-replay, postgres, redis
```

Everything is on one address, and only the `gateway` can be reached from outside. A Cloudflare tunnel is included, for
when anyone outside your network drives or watches. The pictures of cars and tracks are the only thing that is not from
your server. The browser of whoever watches gets them from RaceRoom, at `game.raceroom.com` and
`game.raceroomracing.com`. When it can't reach them, only the pictures are missing.

- `compose.yml` holds what every game shares: `gateway`, `postgres`, `identity`, `hub` and `redis`.
- `compose.raceroom.yml` holds the services that are RaceRoom's own.
- `.env` says which files are used, and holds the passwords.
- `compose.raceroom-demo.yml` is only for the [demo server](#a-demo-server).

## Set up the server

You need Docker with Compose, and Git.

```bash
git clone <this repo> race-intelligence
cd race-intelligence
sh deploy/new-env.sh      # creates .env with random passwords
$EDITOR .env              # the tunnel token, or empty COMPOSE_PROFILES if you don't use one
docker compose up -d --build
```

Compose creates the databases, prepares their tables, and then starts the services. The simulators are at
`http://<server>:8080`.

### Cloudflare tunnel

Everything is set up in the Cloudflare dashboard, in this order. Without a tunnel, leave `COMPOSE_PROFILES` empty in
`.env` and skip this.

1. **Ask for a login before the admin portal.** In Zero Trust, add a self-hosted Access application with two addresses,
   `rip.<domain>/admin` and `rip.<domain>/admin/*`, and a policy that allows your own email address. Both are needed,
   because the second doesn't include the first.
2. **Create a tunnel** and put its token in `.env`. Add one public hostname: `rip.<domain>`, with the service
   `http://gateway:8081`.
3. **Turn on Always Use HTTPS** for the domain. The key of a collector is sent with every request, and is only safe on
   HTTPS.

Then run `docker compose up -d`.

- Use the port 8081 and not 8080. Otherwise everybody on the internet counts as one visitor, and a stranger who guesses
  passwords keeps you out too.
- Put no Access login in front of anything but `/admin`. A collector can't sign in there, and its key is the protection.
- Leave Rocket Loader and Web Analytics off. The pages only run their own scripts, and refuse what Cloudflare puts in
  them.
- WebSockets work without any setting.

### Add drivers

Nobody can upload until you add them in the admin portal, at `https://rip.<domain>/admin/`. Its login needs HTTPS or
localhost, so on the network at home it only works on the server itself. Without a tunnel, open an SSH tunnel from your
own computer and leave it running:

```bash
ssh -L 8080:localhost:8080 <user>@<server>
```

Then open <http://localhost:8080/admin/>. The first visit asks for a setup code, which is in the log:

```bash
docker compose logs identity
```

For each driver:

1. Add them, and allow RaceRoom.
2. Create a key, download the settings file with it, and send them that together with the [program](#gaming-pc-the-collector).
3. If you like, link their RaceRoom account. Sessions driven with another account are then marked.

Their sessions also store the name, RaceRoom id, car and timing of everyone else in the race, also of people who don't
use this. The id is how somebody is recognised after they change their name. It is in the database and in the live view.
On stored sessions only the id of the drivers who send data is given, and it is in the laps they export. Tell the
people you race with, if they would want to know.

If you forget the password, this prints a new one:

```bash
docker compose exec identity dotnet RaceIntelligence.Identity.Api.dll reset-password <name>
```

With an HTTPS proxy of your own instead of Cloudflare, send everything on to port 8080. With
[Caddy](https://caddyserver.com) installed on the server, this is its whole configuration:

```
rip.<domain> {
    reverse_proxy localhost:8080
}
```

Everybody then counts as one visitor. If the address is on the internet, let the proxy ask for a login on `/admin` too.

### Update

```bash
git pull
docker compose pull --ignore-buildable
docker compose build --pull
docker compose up -d
```

The first `pull` is for PostgreSQL and `cloudflared`, which are not built here. Without it they stay at the version that
was downloaded first, without security fixes.

`docker compose ps` shows how each service is. `unhealthy` means that it runs but can't do its work, for most because the
database doesn't answer. `docker compose logs <service>` says more, and this shows what the last checks were answered:

```bash
docker inspect --format '{{range .State.Health.Log}}{{.Output}}{{end}}' $(docker compose ps --quiet <service>)
```

Collectors have to be updated too. Until there is a release, server and collectors must come from the
same commit.

`--pull` fetches newer base images. Without it, an old .NET image can fail the build with "Requested
SDK version".

### Turn on replays

An `.env` made before 24 December 2026 has no key for them. Everything else works, but stored sessions
have no Replay button. Add a key, which can be any 48 random letters and digits, and start again:

```bash
echo "RACEROOM_REPLAY_KEY=$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')" >> .env
docker compose up -d
```

Anyone who can open the dashboard can start a replay, pause it and change its speed. Two can play at the
same time.

### The live view when something stops

Two hubs run at the same time, and share the races through Redis. There is nothing to set up. For another number, set
`HUB_COPIES` in `.env` and run `docker compose up -d`.

| What happens | For those who watch |
|---|---|
| **A hub is stopped** | The page connects to the other one by itself, and the race goes on with the laps it has. The timing stands still for a second or two |
| **A hub crashes** | The same, but the timing stands still for about 5 seconds. A lap that ended in the last second before it can lack its time |
| **A hub hangs** | The same, but it takes about 20 seconds before anybody can be sure of it |
| **You update** | As when a hub is stopped, for as long as both take to start. The next version may not be able to read what the old one saved. Then the race begins again |
| **Redis is stopped** | The live view stands still until it is back, and then goes on. After more than an hour the races begin again |
| **Redis crashes, or the power goes** | The same, but it goes on from what was on the disk, which is usually 10 seconds old. A race that began after that gets a new address |

Uploads and stored sessions are not affected by any of it.

- **The limit on new connections is for each hub**, so with two of them one address can open twice as many.
- **The volume `live-races` has nothing that is worth keeping.** It only holds the races that are being driven right now.

### Classes that count as one

RaceRoom has a class of its own for each DTM season, though since 2021 they are GT3 cars like those in GTR 3. The RaceRoom
dashboard counts such classes as one: they have the same colour and shape, and places in one class. Each car keeps the logo of its
own class. From the start that goes for all 15 classes with GT3 cars, and you need no file for it.

To choose for yourself, put a `dashboard.json` in `settings/raceroom` on the server. This one has the GT3 cars of today
and the touring cars:

```json
{
  "carClasses": {
    "GT3": ["GTR 3", "DTM 2024", "DTM 2025", "DTM 2026"],
    "Touring cars": ["WTCR 2018", "WTCR 2019"]
  }
}
```

You choose the name before the list. The names in it are RaceRoom's, which you see when you point at a logo. To begin with
the list that comes with the dashboard, copy it out:

```bash
docker compose cp raceroom-dashboard:/web/apps/raceroom/dashboard.json settings/raceroom/
```

- **Load the page again to see a change.** Nothing has to be built or restarted. Stored sessions follow too, because the
  database keeps RaceRoom's own class.
- **Your file replaces the whole list.** With `"carClasses": {}` no classes count as one. Delete the file to have the usual
  list back.
- **An update never changes your file,** so a new DTM season is something you add yourself. Git leaves the folder alone.
- **A mistake doesn't stop the pages.** If the file cannot be read, what was there before still counts. A name that
  RaceRoom doesn't have is left out, and so is one that is in another class already. This says which:
  `docker compose logs raceroom-dashboard`.
- The [demo server](#a-demo-server) uses the same file, when it is started from the same folder.

### Start over with empty databases

There is no release yet, so a change to the tables is made in the one migration that there is, and an existing
database can't be converted. `raceroom-migrate` then stops with `relation "..." already exists`, and the new version does not
start. Pull requests say when that happens.

Everybody has to stop their collector first, and start the new one afterwards. A collector that goes on sends to a
recording that is gone, and what it sends is lost.

This **permanently deletes** every stored session, lap and driver. People, their keys and the admin login stay, so
nobody needs a new key. The new version is built first, because the old one would make the old tables again:

```bash
git pull
docker compose build --pull
docker compose stop raceroom-ingest raceroom-read raceroom-replay
docker compose exec postgres dropdb -U postgres --force raceroom
docker compose up -d
```

This **permanently deletes** those too:

```bash
docker compose down --volumes
docker compose up -d --build
```

### Moving from `compose.test.yml`

That file is gone. Remove its containers first. This also **permanently
deletes** their database:

```bash
docker compose -p race-intelligence-test down --volumes
```

Then rename the old `.env`, because the script does not replace one that exists:

```bash
mv .env old.env
sh deploy/new-env.sh
```

Copy the tunnel token from `old.env`, and start with `docker compose up -d --build`. Last, set the Cloudflare tunnel up
as [above](#cloudflare-tunnel).

### Moving from four addresses

Until 26 December 2026 the dashboard, the hub, the read API and the ingest API had an address each. Nobody can use the
old ones afterwards, so do this when nobody drives.

1. Whoever arranged charts of their own: export them on the old address, with Edit and then Export. Browsers keep them for each
   address.
2. On the server: `git pull`, then `docker compose up -d --build`. `HUB_ORIGIN`, `RACEROOM_DASHBOARD_ORIGIN` and
   `RACEROOM_READ_ORIGIN` in `.env` are not used any more and can be removed.
3. In Cloudflare: do the steps [above](#cloudflare-tunnel), and delete the four old hostnames of the tunnel.
4. On each gaming PC: the new [collector](#gaming-pc-the-collector) with its settings file. Environment variables from before
   (`Collector__…`) go before the file, so remove them.

## A demo server

A second server with simulated races, for showing the project to others or trying a new version. It has
three stored weekends, at Knutstorp, Brands Hatch and Monza, and a weekend that is always running with two drivers in it.

```bash
sh deploy/demo.sh
```

Then open <http://localhost:3300/raceroom/>. The stored races take about four minutes the first time, and 1.7 GB. If
there is no live race, wait a little: there are about two minutes between two weekends.

It has its own containers, database, passwords and ports, so it can run next to a real server, on the same
computer, without touching it. It needs Docker Compose 2.24.4 or later. It uses port 3300 and has no tunnel. The live races are only shown and never stored, so it does not grow.

From another computer, open it with the name or address of the server instead of `localhost`. The cars, the two drivers
and the length of the races are in `.env.demo`.

| | |
|---|---|
| Update it after `git pull` | `sh deploy/demo.sh pull --ignore-buildable`, `sh deploy/demo.sh build --pull`, then `sh deploy/demo.sh` |
| Stop it | `sh deploy/demo.sh stop` |
| Follow the simulated drivers | `sh deploy/demo.sh logs --follow raceroom-demo-driver-1 raceroom-demo-driver-2` |
| Remove it with everything in it | `sh deploy/demo.sh down --volumes` |

When a new version doesn't know a car or class in your `.env.demo`, take that line from `.env.demo.example` again.

The history is made once. To make it again, for example after a change to the tables or the simulator, remove
everything and start again.

## Database logins

Every database has its own, and none of them can open another one:

| Login | Used by | Can |
|---|---|---|
| `raceroom_owner` | The migrations | Change tables |
| `raceroom_writer` | `raceroom-ingest` | Add and change rows. Delete only what is left over when two sessions become one, and names that RaceRoom took off a livery. Never telemetry or a recording |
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

Make the program once, on a computer with the .NET SDK, in a new folder. In one that a collector has run in, the key
of that driver would be sent along:

```powershell
dotnet publish src/RaceIntelligence.Collector.RaceRoom -p:PublishProfile=ForDrivers -o C:\race-collector
```

That folder is all that a driver needs, on a 64-bit Windows computer. Nothing has to be installed. It holds no key and no address, so the
same one can be sent to everybody.

Each driver then puts one more file in the folder, `appsettings.json`, and starts
`RaceIntelligence.Collector.RaceRoom.exe`. The admin portal makes that file:

1. Open the driver, or add them, and choose RaceRoom under **May upload**.
2. Under **Collector keys**, write a **Name on the dashboard**, such as `Kevin Magnussen`, and press **Create key**. Everybody
   who can open the dashboard can see this name, so don't write anything private or personal in it.
3. The **Server address** is the one that you have the portal open at. Change it if that computer uses another one, such as
   the address on your own network. On localhost, also through an SSH tunnel, it is empty and you have to fill it in. Then press **Download appsettings.json for RaceRoom**.

The file can only be made together with a new key, because the server does not keep the key itself. This is what is in it:

```json
{
  "Collector": {
    "Ingest": {
      "BaseUrl": "https://rip.<domain>/raceroom/ingest/",
      "ApiKey": "<the driver's key>"
    },
    "Live": {
      "BaseUrl": "https://rip.<domain>/",
      "ApiKey": "<the same key>",
      "ClientId": "<any UUID>",
      "ClientName": "Kevin Magnussen"
    }
  }
}
```

- **`ClientName` is public.** It is the name from step 2, which the dashboard shows until it knows the driver. Whoever writes
  the file by hand must not put anything private or personal there either.
- **A new version doesn't touch the file**, because the program comes without one. Put the new program over the old one.
- **Each driver gets their own key**, for storing and for the live view alike. Revoking it stops
  that driver within a minute and leaves everyone else uploading.
- **`https://`, not `http://`.** The key is sent on every request, and `http://` lets everybody on the way read it. At home
  the addresses can be `http://<server-lan-ip>:8080/raceroom/ingest/` and `http://<server-lan-ip>:8080/`.

A collector always sends the live view. To not store anything, start it with `--no-ingest`. All settings are in
[development.md](development.md#configuration-reference).

### What it does when things go wrong

Worth knowing before a race rather than during one.

| | Behaviour |
|---|---|
| **RaceRoom not running** | Logs it and polls every 2 seconds. Starting the game is picked up within about 2 seconds. Not an error. |
| **Ingest API down** | The archive worker holds the current write and retries outages with delays from 1 to 30 seconds until recovery or shutdown. Later events queue in capture order. A permanent rejection or a sixth HTTP 500 from the HTTP retry policy logs an error and skips the write. A failed registration at that point skips the whole session. |
| **Identity service down** | Collectors the server has seen since it started carry on. Others wait and keep their data, as when the ingest API is down. |
| **Key revoked** | Uploading and the live view stop within a minute. What the collector still had queued for that session is dropped. |
| **Live hub down** | Connects to the other hub. Without any, it tries again with 1s to 30s backoff, logging "Archiving is unaffected." |
| **Buffer full** | Keeps polling. At 20,000 queued items it no longer stores new samples and the timing of the other cars, counts what is lost and logs warnings. The live view goes on. It reserves 64 more slots for session and lap events. |
| **A setting is missing or wrong** | It says which one, and the window stays open until a key is pressed. |
| **Key wrong or not known** | The live view logs that the hub does not accept the key, and tries again every 30 seconds at most. |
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
curl http://<server>:8080/live/rooms          # {"type":"roomList","rooms":[]} until someone drives
docker compose ps -a                          # the -database and -migrate services show Exited (0)
docker compose logs -f hub
```

Then start a collector while RaceRoom is closed. The hub's log should show it connecting, with the
driver's name. That tells you the server, the key and the network are fine before the game is involved.

Try this once before a race: stop `raceroom-ingest` during a session and see that the dashboard carries
on. Then restart the hub and see that the race is on the list of sessions again.
