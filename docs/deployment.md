# Deployment

How to run the platform on your own server, with a collector on each gaming PC. To take a look, start the
[demo server](#a-demo-server).

## Set up the server

You need Docker with Compose, and Git.

```bash
git clone https://github.com/SCarlsen7757/race-intelligence-platform.git
cd race-intelligence-platform
sh deploy/new-env.sh      # creates .env with random passwords
$EDITOR .env              # the tunnel token, or an empty COMPOSE_PROFILES without a tunnel
docker compose up -d --build
```

The simulators are at `http://<server>:8080`.

`compose.yml` defines shared services. `compose.raceroom.yml` covers RaceRoom. Only the gateway can be reached from
outside. The browser gets pictures of cars and tracks from RaceRoom's own site.

### Cloudflare tunnel

Use a tunnel for remote drivers or viewers. Otherwise, leave `COMPOSE_PROFILES` empty in `.env`.

Do this in the Cloudflare dashboard, in this order:

1. **Protect the admin portal.** In Zero Trust, add a self-hosted Access application for both `rip.<domain>/admin` and
   `rip.<domain>/admin/*`, with a policy that allows your email address.
2. **Create a tunnel**, and put its token in `.env`. Add the public hostname `rip.<domain>` with the service
   `http://gateway:8081`.
3. **Turn on Always Use HTTPS** for the domain. Collectors send their key with every request.

Then run `docker compose up -d`.

- **Use port 8081, not 8080.** On 8080, all internet users share one login limit. Someone guessing passwords can lock
  you out too. Never publish 8081 yourself.
- **Protect only `/admin`.** A collector can't sign in to Cloudflare.
- **Leave Rocket Loader and Web Analytics off.** The pages block third-party scripts.

### Your own HTTPS proxy

Forward all requests to port 8080. For public access, also make the proxy require a login on `/admin` and `/admin/*`,
which this example for [Caddy](https://caddyserver.com) doesn't do:

```
rip.<domain> {
    reverse_proxy localhost:8080
}
```

## Add drivers

Open the admin portal at `https://rip.<domain>/admin/`. It needs HTTPS or localhost. Without a tunnel, use SSH and open
<http://localhost:8080/admin/>:

```bash
ssh -L 8080:localhost:8080 <user>@<server>
```

On your first visit, enter the setup code from the log:

```bash
docker compose logs identity
```

For each driver:

1. Add them, and choose RaceRoom under **May upload**.
2. Under **Collector keys**, enter a **Name on the dashboard** and press **Create key**. Everyone can see the name, so
   avoid private details.
3. Check the **Server address**, and press **Download appsettings.json for RaceRoom**. On localhost the address is
   empty, so enter one that the gaming PC can reach. Download the file now, as the server doesn't keep the key.
4. Send them the file together with [the collector](#the-collector).
5. You can link their RaceRoom account to flag recordings made with another account.

If you forget your portal password, run this to reset it:

```bash
docker compose exec identity dotnet RaceIntelligence.Identity.Api.dll reset-password <name>
```

**Tell the people you race with.** The server also stores everyone else's name, RaceRoom id, car and timing data. The
live view shows these details.

## The collector

Build the collector once with the .NET SDK. Use a fresh folder to avoid sending anyone's key:

```powershell
dotnet publish src/RaceIntelligence.Collector.RaceRoom -p:PublishProfile=ForDrivers -o C:\race-collector
```

The same build runs on any 64-bit Windows PC. Each driver adds their `appsettings.json` to the folder and runs
`RaceIntelligence.Collector.RaceRoom.exe` before opening RaceRoom or with the collector minimised.

The file looks like this:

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

At home the addresses can be `http://<server>:8080/raceroom/ingest/` and `http://<server>:8080/`. Over the internet, use
`https` to protect the key in transit. The other settings are in [Configuration](configuration.md#collector).

To show a race without storing it, start the collector with `--no-ingest`.

### When something goes wrong

| | What the collector does |
|---|---|
| RaceRoom isn't running | Looks again every 2 seconds |
| The server can't be reached | Queues data and retries. At 20,000 items (about five minutes of driving), it starts dropping samples and logs a warning |
| The live hub can't be reached | Keeps recording, and tries again |
| The key is wrong or revoked | Logs the error. Queued uploads are lost |
| A setting is wrong | Names it and waits for a key press |
| The collector crashes | Stops until you restart it |

It writes to the console and to `logs/collector-<date>.log` beside the program, and keeps 14 files. Stop it with Ctrl+C.

## Update

```bash
git pull
docker compose pull --ignore-buildable
docker compose build --pull
docker compose up -d
```

Update the collectors too. Until the first release, build them from the same commit as the server. Drivers replace the
old program and keep their `appsettings.json`.

### Start again with empty databases

Until the first release, updates may change tables. If so, the pull request flags it and `raceroom-migrate` stops with
`already exists`. Stop all collectors. This **permanently deletes** all data, including drivers and their keys:

```bash
docker compose down --volumes
docker compose up -d --build
```

## Check that it works

```bash
docker compose ps -a                          # -database and -migrate are Exited (0), the rest healthy
curl http://<server>:8080/live/rooms          # {"type":"roomList","rooms":[]} until somebody drives
docker compose logs -f hub
```

Start a collector with RaceRoom closed. If the key is valid and the server is reachable, the hub logs the driver's name.

When a service is `unhealthy`, its log says why: `docker compose logs <service>`.

## When a part of the server stops

Two hubs run by default. Change `HUB_COPIES` in `.env` to run more or fewer.

| | Live view | Recording |
|---|---|---|
| A hub stops | Resumes on the other hub after 1–2 seconds, about 5 after a crash or 20 if a hub hangs | Continues |
| Redis stops | Freezes until Redis returns. Races restart after outages over an hour | Continues |
| An update | Freezes while the hubs start. Races may restart | Queued by collectors |

## Classes that count as one

RaceRoom has a class for each DTM season. Recent seasons use GT3 cars. The dashboard groups all 15 GT3 classes under one
colour and ranks them together.

To customise the groups, copy and edit the list:

```bash
docker compose cp raceroom-dashboard:/web/apps/raceroom/dashboard.json settings/raceroom/
```

```json
{
  "carClasses": {
    "GT3": ["GTR 3", "DTM 2024", "DTM 2025", "DTM 2026"],
    "Touring cars": ["WTCR 2018", "WTCR 2019"]
  }
}
```

- Hover over a logo to see RaceRoom's class name.
- Load the page again to see the change. It also applies to stored sessions.
- Your file replaces the list. `"carClasses": {}` disables grouping. Delete the file to restore the defaults.
- Check for errors: `docker compose logs raceroom-dashboard`.

## Database logins

| Login | Used by | Can |
|---|---|---|
| `raceroom_owner` | The migrations | Change tables |
| `raceroom_writer` | `raceroom-ingest` | Add and change rows. It can't delete telemetry or recordings |
| `raceroom_reader` | `raceroom-read`, `raceroom-replay` | Read |
| `identity_owner`, `identity_writer` | The identity service | As above, plus DELETE for the writer |

To change one of these passwords, edit `.env` and run `docker compose up -d`. `POSTGRES_PASSWORD` can't be changed this
way.

To look at the data:

```bash
docker compose exec postgres psql -U postgres raceroom
```

## A demo server

Use the demo server to show the project or test a new version. It has three stored weekends and one running
continuously. It needs Docker Compose 2.24.4 or later.

```bash
sh deploy/demo.sh
```

Open <http://localhost:3300/raceroom/>. Setup takes about four minutes and uses 1.7 GB. Separate containers, database
and ports let the demo run alongside a real server.

| | |
|---|---|
| Update | `sh deploy/demo.sh pull --ignore-buildable`, `sh deploy/demo.sh build --pull`, then `sh deploy/demo.sh` |
| Stop | `sh deploy/demo.sh stop` |
| Remove everything | `sh deploy/demo.sh down --volumes` |

The cars, drivers and length of the races are in `.env.demo`.
