#!/bin/bash
set -eu
until pg_isready -q; do sleep 1; done
for db in froststreamdb rauthydb openfgadb; do
  if [ "$(psql -tAc "SELECT 1 FROM pg_database WHERE datname = '$db'")" != '1' ]; then
    createdb "$db"
  fi
done
# Only create credentials on first boot. Never reset an existing role's password.
psql -Xq -v ON_ERROR_STOP=1 <<'SQL'
\getenv password RAUTHY_DB_PASSWORD
SELECT format('CREATE ROLE rauthy LOGIN PASSWORD %L', :'password')
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname='rauthy') \gexec
DO $$ BEGIN
  IF EXISTS (SELECT FROM pg_roles WHERE rolname='rauthy'
             AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls))
  THEN RAISE EXCEPTION 'Unsafe Rauthy database role'; END IF;
END $$;
ALTER DATABASE rauthydb OWNER TO rauthy;
REVOKE ALL ON DATABASE rauthydb FROM PUBLIC;
SQL
PGPASSWORD="$RAUTHY_DB_PASSWORD" psql -Xq -U rauthy -d rauthydb -c 'SELECT 1' >/dev/null
