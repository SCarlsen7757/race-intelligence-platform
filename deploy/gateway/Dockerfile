# The gateway: Caddy with the routes of the server.
#
# Build from the REPOSITORY ROOT, not from this directory:
#   docker build -f deploy/gateway/Dockerfile .
FROM caddy:2-alpine
COPY deploy/gateway/Caddyfile /etc/caddy/
COPY deploy/gateway/games /etc/caddy/games
RUN caddy validate --config /etc/caddy/Caddyfile
# Its ports are free for everybody, and it writes nothing.
USER nobody
EXPOSE 8080 8081
