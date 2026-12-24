#!/bin/sh
# Creates .env from .env.example, with a new random value for every empty password and key.
# Another file can be named, such as .env.demo.
set -eu
cd "$(dirname "$0")/.."
file=${1:-.env}

if [ -e "$file" ]; then
  echo "$file exists already. Not changing it." >&2
  exit 1
fi

umask 077
# Without the carriage returns that a checkout on Windows can add.
tr -d '\r' < "$file.example" | while IFS= read -r line; do
  case "$line" in
    *_PASSWORD= | *_KEY=) echo "$line$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')" ;;
    *) printf '%s\n' "$line" ;;
  esac
done > "$file"

echo "Created $file. Now set the addresses in it."
