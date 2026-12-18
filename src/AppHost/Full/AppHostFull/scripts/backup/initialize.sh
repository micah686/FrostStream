#!/bin/bash
set -e
umask 077
cd /backups
mkdir -p pgbackrest openbao wrapper-state/pgbackrest-lock
chown postgres:postgres .
chown -R postgres:postgres pgbackrest openbao wrapper-state
chmod 700 . pgbackrest openbao wrapper-state wrapper-state/pgbackrest-lock
