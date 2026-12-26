# The RaceRoom dashboard: a TanStack Start app on Node, its own service on its own origin.
#
# Build from the REPOSITORY ROOT, not from this directory:
#   docker build -f web/apps/raceroom/Dockerfile .
#
# The image is the same everywhere and takes no build arguments. HUB_URL and READ_URL are RUNTIME
# variables: server.mjs reads them at startup and injects them into the document, so repointing a
# deployment is a restart rather than a rebuild.
#
#   * Neither has a default. server.mjs refuses to start without both, rather than falling back to
#     localhost and serving a dashboard whose every visitor opens a socket to their OWN machine.
#   * HUB_URL must be the PUBLIC https origin, not an internal one like http://web:8080. The socket
#     scheme follows the hub's origin, so an http:// value gives a ws:// URL that browsers block as
#     mixed content on an https page. server.mjs warns about that combination.

FROM node:26-slim AS manifests
WORKDIR /web
# The manifests alone first, so the install layers below survive source edits. Every workspace's is
# needed, because the one lockfile covers them all.
COPY web/package.json web/package-lock.json ./
COPY web/packages/shared/package.json packages/shared/
COPY web/apps/admin/package.json apps/admin/
COPY web/apps/raceroom/package.json apps/raceroom/

FROM manifests AS build
# `ci` rather than `install`: it installs exactly the lockfile and fails if the two disagree.
RUN npm ci
COPY web/ ./
# Type checks first, so a type error fails the image build rather than shipping.
RUN npm run build --workspace apps/raceroom

FROM manifests AS app
ENV NODE_ENV=production

# Production dependencies only. The built server still needs them: it is a Node server, not a
# bundled-everything artifact.
RUN npm ci --omit=dev --workspace apps/raceroom && npm cache clean --force

WORKDIR /web/apps/raceroom
COPY --from=build /web/apps/raceroom/dist ./dist
# The entry that actually listens. dist/server/server.js only exports a fetch handler, so running it
# directly exits 0 immediately.
COPY web/apps/raceroom/server.mjs web/apps/raceroom/headers.mjs web/apps/raceroom/replayProxy.mjs ./

ENV PORT=3000
EXPOSE 3000

# The node image ships this unprivileged user; the app only ever reads its own bundle.
USER node

# Node directly rather than `npm start`, so signals reach the process and `docker compose stop` does
# not wait for the 10-second kill timeout.
CMD ["node", "server.mjs"]
