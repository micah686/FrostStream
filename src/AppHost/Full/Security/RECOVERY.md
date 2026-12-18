# Full recovery rehearsal

Run from the repository root after building the solution and installing the frontend dependencies and Playwright Chromium. The rehearsal requires the Aspire CLI, Python 3 with PyYAML, Docker Compose and enough disk space for two independent Full database volumes. It accepts no installation directory. Never point the rehearsal at existing data.

```sh
python3 src/tooling/recovery/verify-baselines.py
dotnet run --project src/Tests/BackupBundleTests
python3 src/Tests/RauthyContract/run.py
python3 src/tooling/recovery/check-rauthy-recovery.py --startup-only
python3 src/tooling/recovery/check-rauthy-recovery.py
```

The `--startup-only` check publishes a fresh Full package and uses a disposable Compose project. It forces `backup-init` to exit with code 42 and checks that Postgres stays stopped. It then starts Postgres, OpenBao, OpenFGA and Rauthy with the original scripts, checks all six setup jobs for exit code zero, and recreates the containers with the same volumes. A database table and an OpenBao secret confirm that state survived. The check removes its test volumes and locally built Postgres image on exit.

## Material to preserve

- Keep the matching PostgreSQL backup, all required WAL and pgBackRest dependencies, and the paired OpenBao Raft snapshot and checksum. Logical backups need directory dumps of `froststreamdb`, `rauthydb` and `openfgadb`. A logical dump does not include PostgreSQL roles. Provision the original restricted `rauthy` login with the escrowed password before logical restore.
- Keep a **separate protected escrow** for the private Compose `.env`, original Rauthy encryption material including `ENC_KEYS` and `ENC_KEY_ACTIVE`, and the verified Rauthy configuration volume. Preserve all key versions needed for the backup. Keep the same issuer, client credentials, API keys, cluster secrets and database passwords. Preserve the release and matching Compose definition.
- Escrow OpenBao's original `openbao-bootstrap/init.env` and the entire `froststream-data-protection-keys` volume with ownership and permissions intact. Keep the escrow encrypted and restrict access independently of database backups. The temporary rehearsal uses private local files and deletes them on exit. It does not provide durable escrow.
- Protect media separately. This exercise checks identity and authorization data. It does not recover media files, search indexes or optional chat history.

## Recovery checks

1. Stop application writers. Keep the source volumes untouched. Use an isolated network and empty destination volumes. Review every writable bind source before startup. Preserve the original public issuer and callback origin in the isolated environment.
2. Verify checksums and run deep checks against scratch PostgreSQL. The packaged service restores each logical dump to a temporary cluster. It also restores the physical bundle and checks for user tables in all three databases.
3. Restore the private settings and verified configuration before starting Rauthy. The rehearsal restores the original verification marker and regenerates the managed configuration from the matching settings. Never fabricate this marker or re-run first boot against a recovered database. If a key is missing, stop and recover the original escrow. A newly generated key cannot decrypt the old records.
4. Restore the selected pgBackRest set with stanza `main` into the empty PostgreSQL volume. Restore the checksum-verified paired snapshot in the isolated OpenBao instance, put back the original initialization material and Data Protection keys, then unseal with the original keys.
5. Request a search rebuild on DataBridge for the restored database. Start the verification jobs and WebAPI. Compare database probes, OpenBao secrets and the complete set of OpenFGA relationship tuples before logging in. Verify original GUIDs and subjects, directory results, both administrators' private playlists, denial for the ordinary user and loss of access after demotion.

The optional media check remains available in [check-rauthy.mjs](../../../tooling/installation/check-rauthy.mjs) with `--media-url`, `--media-file` and `--import-media-file`. It requires a separate disposable stack with the worker, media processor and distinct download and incoming import fixtures. Credentials are supplied on standard input, using the same JSON structure as the package rehearsal. Never put credentials on the command line.
