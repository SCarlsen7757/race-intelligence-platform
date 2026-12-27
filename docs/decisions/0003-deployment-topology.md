# 0003 — Deployment topology: containers, four origins, one tunnel

**Status:** Accepted, and exercised by the first test deployment. **Amended** for a collector on
another person's network: the ingest API is now published (see "The ingest API is published too"
below, which replaces the section that kept it off the tunnel). Two counts in the original text were
already wrong before that amendment and are corrected here — the process list omitted the read API,
and the title said two origins when there were three. **Partly replaced by**
[0004](0004-shared-code-and-per-game-services.md): each game now has its own dashboard and compose
file, and collector keys belong to drivers. And by [0007](0007-one-address.md): the server has one address,
so the four hostnames, the lists of origins and the shared client address below are gone. And by
[0009](0009-several-hubs.md): there are several hubs, which share the races through Redis.
**Relates to:** [0001 — per-simulator storage](0001-per-sim-storage.md), whose "N deployments" cost
this file is the first concrete instance of.

---

## Context

Nothing had ever been deployed. `src/RaceIntelligence.AppHost/AppHost.cs` orchestrates the whole
pipeline for local development and says in its own header that it is not the production topology,
but nothing described what the production topology *was*. The repo had no Dockerfile, no compose
file, no `.dockerignore`, and no `ASPNETCORE_URLS` anywhere — the packaging simply did not exist.

The first real test session needs the backend on a home-server VM, the collector on the gaming PC,
and the dashboard reachable from outside the house.

## Decision

**Five processes, split by where they can physically run.**

The collector runs on a gaming PC and nowhere else. It reads a Windows named shared-memory block
(`$R3E`) that exists only while RaceRoom is running, so it is not containerised and does not appear
in the compose file. There may now be more than one of them, on more than one network. Everything
else — PostgreSQL, the ingest API, the read API, the live hub, the dashboard — runs in containers on
the server.

**Images are built from a clone on the server; there is no registry.**

Consistent with the versioning rule in `CLAUDE.md`: there are no tags, nothing is released, and
every process is expected to come from the same commit. A registry would introduce exactly the
version skew the project has decided it does not yet have.

**Migrations are a one-shot container, not a startup step.**

Both API hosts apply migrations only in Development; production is deliberately out-of-band. Rather
than delete that guard, the compose file supplies the missing out-of-band step: a self-contained EF
Core migration bundle in its own image, which everything needing a prepared schema waits on with
`service_completed_successfully`. A failed migration is then a container that exited non-zero with
its own logs, rather than an API in a restart loop — and it stays correct if the API is ever run
with more than one replica.

**Four public hostnames, because the dashboard, the hub and the read API are genuinely three
origins — and the ingest API is a fourth thing that is not an origin at all.**

The dashboard is a Node service; the browser loads the page from it and then opens its WebSocket
*straight at the hub*, not proxied back through Node. One hostname would mean putting the hub behind
the dashboard's path space and reintroducing the proxy hop that arrangement exists to avoid. So:
`race-web.*` to the dashboard, `race-api.*` to the hub, `race-read.*` to the read API, and those two
back-end services name the dashboard's public origin in their allowlists.

`race-ingest.*` is the fourth, and it is different in kind: no browser ever opens it. A collector is
configured with it directly. That is why the ingest API has no origin allowlist and should not grow
one — an `Origin` header is something browsers send and console applications do not, so a list to
check it against would be theatre. The cost is real and stated plainly under Consequences: it is the
one published service without that layer.

The read API is the third because history is not live state and the hub holds none: it has no
database credentials by design, and giving it some to serve one more route would undo the property
that makes it the safe service to expose. See [0001](0001-per-sim-storage.md) for why the read API
is per-simulator and why it is not simply more endpoints on the ingest host.

**The ingest API is published too — and the reason it was not has been discharged, not waived.**

This reverses the original decision, which read: *`Ingest.Api/Auth/ApiKeyFilter.cs` documents its own
key check as a Phase-1 compromise with a non-constant-time comparison and says plainly that it should
not be exposed beyond the LAN. It is therefore absent from the tunnel's ingress.*

That sentence stopped describing the code before this amendment was written. `ApiKeyFilter.cs` no
longer says any of it: the check is one key per driver, looked up by its digest in the identity
service, behind a chained rate limiter. The compose file and
`docs/deployment.md` were corrected when that landed; this file was not, and was for a while the only
place in the repo still asserting the old rationale. Recording that is part of the point — the
reversal is half correction.

The reason the ADR gave was a checklist, so here it is discharged item by item:

- *A non-constant-time comparison.* Gone. A key is 256 random bits and only its SHA-256 digest is
  looked up, so how long the lookup takes says nothing about any key.
- *One shared key, no per-client identity, no rotation.* Gone. Keys belong to drivers and are issued
  and revoked in the admin portal. The hub uses the same ones.
- *No rate limiting.* Gone. A concurrency limiter bounds in-flight decode and database work, and
  token buckets bound arrival rate — chained, because a request here is either one lap result or an
  eight-megabyte batch, and counting requests alone would be the wrong unit.
- *TLS termination.* The tunnel terminates it. This matters more here than anywhere else in the
  topology: the collector key is presented on every request, so its confidentiality is exactly the
  transport's, and the same check is worth nothing over plaintext.
- *The batch body as a denial-of-service surface.* Capped at 8 MB and refused with a 413, checked on
  `Content-Length` and again by lowering the request-body limit so a chunked body is cut off rather
  than buffered. Nothing is decoded before that check.

What is **not** discharged, and is accepted knowingly: the ingest API has no origin allowlist, so it
is the one published service without that layer. See the hostname section above for why adding one
would be theatre rather than defence.

The hub was always the service built for exposure — a key to publish, origin allowlist,
WebSocket keep-alive — and the read API is built for it from the other direction: it holds no key to
leak, writes nothing, and serves only GETs behind its own origin allowlist. All four are published
now.

**That difference is why the read API is a separate process rather than a `MapGet` beside the
existing `MapPost`.** Same database, same table, opposite auth posture — and one service cannot have
two. Publishing both did not change that: one holds keys and accepts writes, the other holds none and
only reads. It was never being on the tunnel that separated them.

**gRPC was considered for the collector→ingest hop, and rejected.**

Both ends are C# sharing `RaceIntelligence.Ingest.Contracts` as a project reference, so the codegen'd
cross-language contracts that are gRPC's main argument buy nothing here — they would replace shared
types with generated ones. Telemetry batches are already binary MessagePack, so the "stop shipping
JSON" win was taken years before the question came up. Against that:

- The live hub cannot be gRPC regardless, because the browser opens a WebSocket straight at it and
  grpc-web needs exactly the proxy hop this ADR exists to avoid. gRPC would mean three transports
  rather than one.
- It has to survive the tunnel. Tunnels and reverse proxies handle end-to-end HTTP/2 with trailers
  inconsistently, and the failure mode is a stream reset mid-race. WebSocket and plain REST are the
  two things every tunnel gets right.
- It needs HTTP/2 end to end, which this deployment does not have. The ingest container serves
  cleartext, where Kestrel offers HTTP/1.1 only, so the collector in this house — the one that exists
  today — could not speak gRPC without also reconfiguring Kestrel for h2c.
- `AddStandardResilienceHandler` applies to every `HttpClient` through `AddServiceDefaults`. gRPC's
  retry configuration is a separate and less capable surface.

Revisit if a non-.NET collector appears. An iRacing or Linux collector in another language is the
case where codegen'd contracts stop being ceremony.

A collector *in the same house* publishes to the hub and the ingest API over the LAN rather than out
through the tunnel and back, which is both lower latency and one less dependency during a race. That
is an optimisation available to one install, not a property of the topology: a collector on another
network necessarily takes the tunnel for both.

**Every service of ours that keeps running has a health check in Compose.** *(Changed on 27 December 2026. Before, only
PostgreSQL had one.)*

`/alive` says that the program runs, and `/health` that it can do its work, which for most is that their database
answers. Both answer in every environment, with one word and no reason, and the gateway has no route to them. A service
starts when what it depends on is healthy, so the hub and the uploads don't start with an identity service that doesn't
work. The gateway waits for nobody, or one broken game would close the whole address. Compose restarts nothing because it is unhealthy.
Something that does, such as Kubernetes, should use `/alive` for that, because a restart does not bring a database back.

## Consequences

- **`HUB_URL` and `READ_URL` reach the dashboard at run time, so the image is portable.** They were
  baked into the client bundle at build time, on the reasoning that the browser has no environment
  to read and the live routes are client-only — true, but it made an image built on one server carry
  that server's hostnames and be useless to anyone else. The browser can be told at run time; it
  just has to be told by somebody, and `server.mjs` is somebody: it reads both origins and injects
  them into the document's head. `docker build` now takes no deployment-specific arguments, and
  repointing a dashboard is a restart.
  The sharp edge did not disappear, it moved: `HUB_URL` must still be the public `https://` origin,
  because the socket scheme is derived from that value and an internal `http://` address produces a
  `ws://` URL browsers block as mixed content. It is now set by whoever deploys rather than whoever
  builds, so it is more likely to be got wrong, not less — which is why the dashboard refuses to
  start without both values and warns when one is plain http.
- **Every secret guards one thing.** Each database login, the key between services and each driver's
  collector key are separate, so a leak of one does not open the rest.
- **A second simulator means a second stack.** This is ADR 0001's "N deployments" cost arriving in
  concrete form: another database, ingest API, read API, migration bundle and dashboard. The hub
  is shared and does not multiply.
- **Nothing here applies forwarded headers**, and publishing the ingest API gave that a price. No
  `UseForwardedHeaders`, `UseHttpsRedirection` or `UseHsts` exists anywhere, which is why the
  services sit behind a tunnel without complaint. Request logs show the tunnel's address rather than
  the client's, and any future scheme-dependent code would be wrong behind the proxy. New with this
  amendment: the ingest rate limiter chains a per-remote-address bucket as its backstop against a
  caller rotating fabricated keys, and behind the tunnel every remote collector presents the same
  address — so that bucket degrades from a per-client limit to one aggregate cap. Accepted, because
  the limiters above it still partition per collector and two drivers sit far under the aggregate.
  What is lost is isolation: a flood of fabricated keys shares a bucket with real collectors instead
  of being contained away from them. Trusting `X-Forwarded-For` to recover it was considered and not
  taken — it needs `KnownProxies`/`KnownNetworks` pinned to an address Docker assigns dynamically,
  and a forgeable partition key is worse than an aggregate one.
- **HTTP/2 reaches only the tunnel leg.** The collector's ingest client requests HTTP/2 but accepts
  lower, so a remote collector negotiates h2 over TLS at the edge while a collector on the LAN keeps
  talking HTTP/1.1 to the container's cleartext endpoint. That asymmetry is deliberate: forcing the
  LAN leg would mean demanding an exact version from the client, turning any plaintext or
  proxy-terminated hop into a failure instead of a downgrade.
