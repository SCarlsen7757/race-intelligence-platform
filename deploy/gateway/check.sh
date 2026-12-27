#!/bin/sh
# Checks a running server from outside: what the gateway opens, what it refuses, and whom it believes. It changes
# nothing, but uses up the login attempts of this computer for a minute.
#
#   sh deploy/gateway/check.sh http://localhost:8080 race-intelligence
#
# The second is the name of the Compose project. The tunnel's port can only be reached from inside its network.
set -eu
home=$1
project=$2
failed=0

# --path-as-is, because curl would tidy the disguised addresses up.
from_home() { curl -s --path-as-is -o /dev/null -w '%{http_code}' --max-time 10 "$@" || true; }
from_tunnel() {
  docker run --rm --network "${project}_default" curlimages/curl:latest \
    -s --path-as-is -o /dev/null -w '%{http_code}\n' --max-time 10 -H 'X-Forwarded-Proto: https' "$@" || true
}

expect() { # what, wanted, got
  if [ "$2" = "$3" ]; then echo "ok      $1"; else echo "FAILED  $1: $3 instead of $2"; failed=1; fi
}

for path in / /favicon.ico /sims /admin/ /live/rooms /raceroom/ /raceroom/api/v1/sessions /raceroom/guide; do
  # It may only just have been started.
  for _ in $(seq 30); do
    got=$(from_home "$home$path")
    [ "$got" = 200 ] && break
    sleep 2
  done
  expect "$path" 200 "$got"
done

expect 'nothing is there' 404 "$(from_home "$home/nothing")"
for path in /admin /raceroom; do expect "$path leads on" 302 "$(from_home "$home$path")"; done

expect 'an unknown key can not upload' 401 \
  "$(from_home -X POST -H 'X-Api-Key: unknown' "$home/raceroom/ingest/api/v1/recordings")"

# What the services ask each other stays inside, however it is written.
for path in /service/v1/keys/resolve /admin/../service/v1/keys/resolve /admin/%2e%2e/service/v1/keys/resolve \
  /admin/..%2fservice/v1/keys/resolve /admin//../service/v1/keys/resolve /live/../service/v1/keys/resolve \
  /raceroom/ingest/service/v1/keys/resolve /admin/service/v1/keys/resolve \
  /admin/a%2fb/../../service/v1/keys/resolve /admin/a%2Fb/%2e%2E/../service/v1/keys/resolve \
  '/admin/a%5cb/../../service/v1/keys/resolve' '/admin/a\b/../../service/v1/keys/resolve'; do
  expect "$path is closed" 404 "$(from_home -X POST -H 'Content-Type: application/json' -d '{}' "$home$path")"
done

# Neither does how the services are.
for path in /health /alive /admin/health /live/health /raceroom/api/health /raceroom/ingest/health /raceroom/ingest/alive \
  /raceroom/ingest/api/../health /raceroom/ingest/api/%2e%2e/health /raceroom/ingest/api/..%2fhealth; do
  expect "$path is closed" 404 "$(from_home "$home$path")"
done

socket() { # the page's address
  from_home --http1.1 --max-time 3 -H "Origin: $1" -H 'Connection: Upgrade' -H 'Upgrade: websocket' \
    -H 'Sec-WebSocket-Version: 13' -H 'Sec-WebSocket-Key: AAAAAAAAAAAAAAAAAAAAAA==' "$home/live/view"
}
expect 'our own page can watch live' 101 "$(socket "$home")"
expect 'the page of another site can not' 403 "$(socket https://another-site.example)"

# The portal has one spelling, which Cloudflare's login is for.
expect 'the tunnel: /admin/' 200 "$(from_tunnel http://gateway:8081/admin/)"
for path in /ADMIN/ /%61dmin/ /admin%2Fapi/v1/account //admin/ /raceroom/../admin/ /./admin/; do
  expect "the tunnel: $path is closed" 404 "$(from_tunnel "http://gateway:8081$path")"
done

# Ten wrong logins a minute from one address. Claiming to be somebody else does not help at home, and through the tunnel
# it is Cloudflare that says who it is, whatever else is claimed.
login='-X POST -H Content-Type:application/json -H Sec-Fetch-Site:same-origin -d {"userName":"nobody","password":"wrong"}'
got=
for i in $(seq 12); do
  # shellcheck disable=SC2086
  got=$(from_home $login -H "CF-Connecting-IP: 192.0.2.$i" -H "X-Forwarded-For: 192.0.2.$i" "$home/admin/api/v1/sign-in")
done
expect 'the twelfth wrong login from home, each under another name' 429 "$got"

# Both from one container, so that only what Cloudflare says is different.
url=http://gateway:8081/admin/api/v1/sign-in
# shellcheck disable=SC2046,SC2086
got=$(from_tunnel $login -H 'CF-Connecting-IP: 192.0.2.98' -H 'X-Forwarded-For: 192.0.2.77' \
  $url $(for _ in $(seq 11); do echo "-o /dev/null $url"; done) \
  --next -s -o /dev/null -w '%{http_code}\n' $login -H 'CF-Connecting-IP: 192.0.2.99' $url | tail -n 2 | tr '\n' ' ')
expect 'the twelfth wrong login through the tunnel, and the first of somebody else' '429 401 ' "$got"

exit $failed
