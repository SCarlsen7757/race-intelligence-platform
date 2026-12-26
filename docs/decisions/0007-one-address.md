# 0007 — One address, with a gateway in front

**Status:** Accepted
**Replaces:** the four public hostnames, the lists of origins and the missing client addresses of
[0003 — deployment topology](0003-deployment-topology.md). The rest of it stands.

## Context

The server needed four public addresses: the dashboard, the hub, the read API and the ingest API. Three of them also had
to be in `.env`, because the page had to know the other two, and those two had to know the page. A wrong one showed as a
page that opens and never connects. The admin portal had no address at all, only a port on the server itself.

One domain with `/admin` and `/raceroom` is easier to give to somebody. A Cloudflare tunnel can choose a service by path,
but it can't remove the first part of the path, and such rules would not exist at home, in the demo or in the tests.

## Decision

**A gateway, Caddy, is the only service with a port. It chooses the service by path.**

| Path | Service |
|---|---|
| `/` | The landing page, which is in the gateway's own image |
| `/sims` | `identity`: the names of the simulators, for the landing page |
| `/admin/` | `identity`: the admin portal and its API |
| `/live/` | `hub`: the live view, and where collectors send it |
| `/raceroom/ingest/` | `raceroom-ingest`, with `/raceroom/ingest` removed |
| `/raceroom/api/` | `raceroom-read`, with `/raceroom` removed |
| `/raceroom/` | `raceroom-dashboard`, unchanged |

- The shared routes are in `deploy/gateway/Caddyfile`. Each game has a file of its own in `games/` beside it, so
  nothing shared changes for a new one ([0004](0004-shared-code-and-per-game-services.md)).
- A page and a portal have to know their own path, because it is in the addresses of their files and links. An API does
  not, so the gateway removes it.
- `/service/v1`, where services ask the identity service about keys, has no route.

**No service knows an address of its own.** A page talks to the address it came from. The hub accepts a page when its
`Origin` is the address that the request was sent to, and a program, which sends none. The read API needs nothing,
because a browser does not give its answers to other sites unless told to.

**The gateway says who is asking, and has a port for each way in.** Services limit how often one address may try a login or a
key. Port 8080 is for home: the address is that of the connection, whatever the request claims. Port 8081 is for the
tunnel: the address is in `CF-Connecting-IP`. Anybody who reaches 8081 could write that header, so it is not published.
This is what 0003 found no safe way to do.

**`/admin` has one spelling on port 8081.** Cloudflare Access protects a path as it is written, and `/ADMIN` and
`/%61dmin` are the same page to the services. Anything but the exact spelling is refused.

## Consequences

- One rule in Cloudflare, no addresses in `.env`, and the same setup through the tunnel, at home and on localhost.
- Every live message passes one process more. Measured on 2,700 messages at the same time with and without it: 0.02 ms more
  in the middle, 0.4 ms for the slowest one in a hundred, 1 ms at most. 0003 avoided a detour through the dashboard's own
  Node process, and the gateway does not take one.
- **The admin portal and the dashboards share an origin.** The browser no longer keeps them apart, so a script smuggled into
  a dashboard could act as an admin who is signed in. The dashboards run only their own scripts. An address of its own
  for the portal would rule it out, and would need a second rule in Cloudflare.
- What a browser saved, such as chart layouts, belongs to the old address. It has to be exported there and imported again.
- `deploy/gateway/check.sh` checks all of this against a running server, and CI runs it.
