# The gateway: Caddy with the routes of the server, and the landing page.
#
# Build from the REPOSITORY ROOT, not from this directory:
#   docker build -f deploy/gateway/Dockerfile .

FROM node:26-slim AS home
WORKDIR /web
# Every workspace's manifest, because the one lockfile covers them all.
COPY web/package.json web/package-lock.json ./
COPY web/packages/shared/package.json packages/shared/
COPY web/apps/admin/package.json apps/admin/
COPY web/apps/home/package.json apps/home/
COPY web/apps/raceroom/package.json apps/raceroom/
RUN npm ci
COPY web/ ./
RUN npm run build --workspace apps/home

FROM caddy:2-alpine
COPY deploy/gateway/Caddyfile /etc/caddy/
COPY deploy/gateway/games /etc/caddy/games
COPY --from=home /web/apps/home/dist /srv
RUN caddy validate --config /etc/caddy/Caddyfile
# Its ports are free for everybody, and it writes nothing.
USER nobody
EXPOSE 8080 8081
