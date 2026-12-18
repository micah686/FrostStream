#!/bin/sh
set -eu

bootstrap_file="/bootstrap/init.env"

write_bootstrap_file() {
  temp_file="${bootstrap_file}.tmp"
  umask 077
  printf 'UNSEAL_KEY=%s\nROOT_TOKEN=%s\n' "$1" "$2" > "$temp_file"
  mv "$temp_file" "$bootstrap_file"
}

until bao operator init -status >/dev/null 2>&1 || [ "$?" -eq 2 ]; do sleep 1; done
if bao operator init -status >/dev/null 2>&1; then
  if [ ! -f "$bootstrap_file" ]; then
    echo 'openbao-bootstrap: vault is initialized but /bootstrap/init.env is missing; restore it from backup before starting dependent services' >&2
    exit 1
  fi
  echo 'openbao-bootstrap: using existing initialization'
else
  echo 'openbao-bootstrap: initializing development storage'
  output="$(bao operator init -key-shares=1 -key-threshold=1)"
  unseal_key="$(printf '%s\n' "$output" | sed -n 's/^Unseal Key 1: //p')"
  root_token="$(printf '%s\n' "$output" | sed -n 's/^Initial Root Token: //p')"
  write_bootstrap_file "$unseal_key" "$root_token"
fi
. "$bootstrap_file"
if bao status >/dev/null 2>&1; then
  echo 'openbao-bootstrap: already unsealed'
else
  bao operator unseal "$UNSEAL_KEY" >/dev/null
fi
# Unseal can return before Raft elects a leader. A failed lookup
# during that window does not mean the application token is absent.
attempts=0
until BAO_TOKEN="$ROOT_TOKEN" bao token lookup >/dev/null 2>&1; do
  attempts=$((attempts + 1))
  if [ "$attempts" -ge 60 ]; then
    echo 'openbao-bootstrap: verify Raft leadership and the matching bootstrap credentials' >&2
    exit 1
  fi
  sleep 1
done
if ! BAO_TOKEN="$OPENBAO_APP_TOKEN" bao token lookup >/dev/null 2>&1; then
  BAO_TOKEN="$ROOT_TOKEN" bao token create -id="$OPENBAO_APP_TOKEN" -policy=root -no-default-policy >/dev/null
fi
if ! BAO_TOKEN="$ROOT_TOKEN" bao secrets list -format=json | grep -q '"secret/"'; then
  BAO_TOKEN="$ROOT_TOKEN" bao secrets enable -path=secret kv-v2 >/dev/null
fi
echo 'openbao-bootstrap: ready'
