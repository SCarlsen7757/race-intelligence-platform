#!/bin/sh
# Starts the demo server, or gives it another Docker Compose command:
#
#   sh deploy/demo.sh                     start it, or update it after a git pull
#   sh deploy/demo.sh logs --follow
#   sh deploy/demo.sh stop
#   sh deploy/demo.sh down --volumes      remove it with everything in it
#
# The project name and the files are fixed here, so none of this can reach a real server next to it.
set -eu
cd "$(dirname "$0")/.."

[ -e .env.demo ] || sh deploy/new-env.sh .env.demo
[ $# -gt 0 ] || set -- up --detach --build

# Compose prefers the shell's variables to those in a file. A shell with the settings of a real server
# would give the demo its passwords and addresses.
unset COMPOSE_PROFILES $(grep -oh '${[A-Z0-9_]*' compose.yml compose.raceroom.yml compose.raceroom-demo.yml | tr -d '${')

exec docker compose --project-name race-intelligence-demo --env-file .env.demo \
  --file compose.yml --file compose.raceroom.yml --file compose.raceroom-demo.yml "$@"
