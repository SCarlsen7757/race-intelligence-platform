#!/bin/sh
# Creates a database and the logins that use it. Safe to run again, which also applies new passwords.
#
#   <database>_owner   creates and changes the tables. Only the migrations use it.
#   <database>_writer  reads and writes rows, as far as WRITER_GRANTS allows.
#   <database>_reader  only reads. Left out without READER_PASSWORD.
#
# Connects as the server's administrator, which nothing else does, through psql's own PG* settings.
set -eu
: "${DATABASE:?}" "${OWNER_PASSWORD:?}" "${WRITER_PASSWORD:?}" "${WRITER_GRANTS:?}"

psql --no-psqlrc --quiet --set=ON_ERROR_STOP=1 --dbname=postgres <<'SQL'
\getenv db DATABASE
\getenv owner_password OWNER_PASSWORD
\getenv writer_password WRITER_PASSWORD
\getenv reader_password READER_PASSWORD
\getenv writer_grants WRITER_GRANTS
\set owner :db _owner
\set writer :db _writer
\set reader :db _reader

SELECT format('CREATE ROLE %I LOGIN', name)
FROM unnest(ARRAY[:'owner', :'writer']) AS name
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = name) \gexec
ALTER ROLE :"owner" PASSWORD :'owner_password';
ALTER ROLE :"writer" PASSWORD :'writer_password';

SELECT format('CREATE DATABASE %I OWNER %I', :'db', :'owner')
WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = :'db') \gexec

-- By default anyone with a login may connect to any database, also to another game's.
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
-- The telemetry writer copies each batch into a temporary table first.
GRANT CONNECT, TEMPORARY ON DATABASE :"db" TO :"writer";

\connect :"db"
-- For every table the owner creates from now on, so a migration never has to think about it.
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" GRANT :writer_grants ON TABLES TO :"writer";
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" GRANT USAGE ON SEQUENCES TO :"writer";

\if :{?reader_password}
  SELECT format('CREATE ROLE %I LOGIN', :'reader')
  WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = :'reader') \gexec
  ALTER ROLE :"reader" PASSWORD :'reader_password';
  GRANT CONNECT ON DATABASE :"db" TO :"reader";
  ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" GRANT SELECT ON TABLES TO :"reader";
\endif
SQL

echo "Database '$DATABASE' is ready."
