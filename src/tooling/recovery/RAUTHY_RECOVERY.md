# Full recovery rehearsal

Run from the repository root after building the solution and installing the frontend dependencies and Playwright Chromium. The rehearsal requires the Aspire CLI, Python 3 with PyYAML, Docker Compose and enough disk space for two independent Full database volumes. It accepts no installation directory. Never point the rehearsal at existing data.

```sh
python3 src/tooling/recovery/verify-baselines.py
dotnet run --project src/Tests/BackupBundleTests
python3 src/tooling/rauthy/check_import.py
python3 src/tooling/rauthy/run.py
python3 src/tooling/recovery/check-rauthy-recovery.py
python3 src/tooling/recovery/check-rauthy-recovery.py --converted
```

The [import rehearsal](../rauthy/IMPORT.md) tests the reviewed conversion twice with a synthetic source, including disabled users, existing secrets and grants before first login. The live browser contract rotates signing keys during active sessions. The package rehearsal uses real WebAPI, NATS, DataBridge, OpenFGA, Rauthy, PostgreSQL and OpenBao. It routes requests through the packaged frontend and shortens the test client's token lifetime to 75 seconds. It injects two additional test accounts and an expiring management key during the disposable first boot. The default run starts with no local identities. The converted run creates two existing owners and private playlists, builds a reviewed map from a synthetic prior directory, freezes allocation and reconciles real OpenFGA memberships. It pins the test provider IDs before boot. It compares every browser subject with that map, checks playlist isolation and verifies the administrator before accepting. Only the converted fixture publishes OpenFGA on a random loopback port. Both runs invalidate the browser ticket bucket with WebAPI stopped and verify rejection of a previously working cookie after restart. These changes apply only to temporary projects.

Use the [cutover runbook](../rauthy/CUTOVER.md) for live deployments. This rollback check returns to the original Rauthy project. The separate import rehearsal accepts a previous DataBridge executable to check a pre-switch application database.

## Material to preserve

- Keep the matching PostgreSQL backup, all required WAL and pgBackRest dependencies, and the paired OpenBao Raft snapshot and checksum. Logical backups need directory dumps of `froststreamdb`, `rauthydb` and `openfgadb`. A logical dump does not include PostgreSQL roles. Provision the original restricted `rauthy` login with the escrowed password before logical restore.
- Keep a **separate protected escrow** for the private `installation.env`, Compose `.env`, original Rauthy encryption material including `ENC_KEYS` and `ENC_KEY_ACTIVE`, and the verified Rauthy configuration volume. Preserve all key versions needed for the backup. Keep the same issuer, client credentials, API keys, cluster secrets and database passwords. Preserve the release and matching Compose definition.
- Escrow OpenBao's original `openbao-bootstrap/init.env` and the entire `froststream-data-protection-keys` volume with ownership and permissions intact. Keep the escrow encrypted and restrict access independently of database backups. The temporary rehearsal uses private local files and deletes them on exit. It does not provide durable escrow.
- Protect media separately. This exercise checks identity and authorization data. It does not recover media files, search indexes or optional chat history.

## Recovery and rollback checks

1. Stop application writers. Keep the source volumes untouched. Use an isolated network and empty destination volumes. Review every writable bind source before startup. Preserve the original public issuer and callback origin in the isolated environment.
2. Verify checksums and run deep checks against scratch PostgreSQL. The packaged service restores each logical dump to a temporary cluster. It also restores the physical bundle and checks for user tables in all three databases.
3. Restore the private settings and verified configuration before starting Rauthy. The rehearsal restores the original verification marker and regenerates the managed configuration from the matching settings. Never fabricate this marker or re-run first boot against a recovered database. If a key is missing, stop and recover the original escrow. A newly generated key cannot decrypt the old records.
4. Restore the selected pgBackRest set with stanza `main` into the empty PostgreSQL volume. Restore the checksum-verified paired snapshot in the isolated OpenBao instance, put back the original initialization material and Data Protection keys, then unseal with the original keys.
5. Start the verification jobs and WebAPI. Compare database probes, OpenBao secrets and the complete set of OpenFGA relationship tuples before logging in. Verify original GUIDs and subjects, directory results, both administrators' private playlists, denial for the ordinary user and loss of access after demotion.
6. For rollback, stop the destination before restarting the source. Verify that post-backup mutations remain on the source and that its original users can log in and access their own playlists. The runner removes both disposable projects and their volumes.

The optional media check remains available in [check-rauthy.mjs](../installation/check-rauthy.mjs) with `--media-url`, `--media-file` and `--import-media-file`. It requires a separate disposable stack with the worker, media processor and distinct download and incoming import fixtures. Credentials are supplied on standard input, using the same JSON structure as the package rehearsal. Never put credentials on the command line.
