# Installation and recovery

Run commands from the repository root. Use a unique Compose project and new private output directory per installation. The installer refuses to overwrite existing output. The [Full deployment guide](../../tooling/rauthy/DEPLOYMENT.md) covers local and HTTPS setup. For an existing Full installation, follow the [cutover and rollback procedure](../../tooling/rauthy/CUTOVER.md) before changing identity providers. Preserve the previous release and its matched recovery set for historical restores.

## Generate and start

Use .NET 11, Aspire CLI, Python 3.10+ with `src/tooling/installation/requirements.txt`, a Docker-compatible engine and Docker Compose. Retain this checkout and its configuration files for the generated builds and mounts. Protect both `.env` and `installation.env`. The default Full profile uses loopback HTTP for Rauthy and a private OpenFGA service. Test production HTTPS separately.

```sh
python3 src/tooling/installation/package.py Lite .artifacts/my-lite
python3 src/tooling/installation/package.py Full .artifacts/my-full
# Optional live chat; creates one additional ClickHouse service.
python3 src/tooling/installation/package.py Lite .artifacts/my-chat-lite --live-chat
# A custom host frontend port still maps to container port 25000.
python3 src/tooling/installation/package.py Lite .artifacts/another-lite --frontend-port 25107

docker compose -p my-lite -f .artifacts/my-lite/docker-compose.yaml up -d --build
python3 src/tooling/installation/check-package.py Lite .artifacts/my-lite --base-url http://127.0.0.1:25000
```

Full uses 20 services with live chat off and 21 with it on, including one-shot initialization jobs. Lite uses 3 or 4. Optional ClickHouse exposes its own health probe. Backends wait for container start and probe an actual query with bounded retries; an unhealthy optional store can reach a Failed schema state without blocking the main application indefinitely. The frontend's `/healthz` reports frontend liveness; `/readyz` proxies application `/health`. Production hosts expose `/health` and `/alive`. Full readiness requires a reply from DataBridge handlers; Lite readiness requires reconciliation, handler registration and scheduler startup. `/api/search/status` reports search separately. `/api/system/integrations` reports search and live-chat **schema startup** state; it is not a continuous ClickHouse availability monitor. A failed optional schema does not bring down the main application.

The installed Podman Compose 1.6.0 client failed to start Full dependents of completed initialization jobs. Full verification used the Docker Compose client against the same Podman API instead. Do not replace `service_completed_successfully` with `service_started` to bypass initialization. Lite has no such one-shot dependencies.

## Schemas and configuration

Full uses the embedded checksummed `src/AppHost/Full/Infrastructure/Postgres/Baseline/001-baseline.sql`, captured from a disposable PostgreSQL 18.3 M001–M098 installation with search intent schema and triggers. Workflow runtime tables are excluded and initialized by the pinned Cleipnir library. Captured timestamps become installation-relative values; cron schedules are recomputed at installation. Baseline DDL, seeds and checksum commit together under an advisory transaction lock. Repeated initialization preserves edits; unknown checksums and populated databases without the new baseline marker fail. The Full initializer adds the issuer map and allocation gate transactionally. Existing supported databases start with allocation disabled. Keep the original column and index names in the checksummed baselines.

SQLite preserves its checksummed application v1 catalog and explicit v2–v4 steps, workflow v1, local transport initialization and search-intent initialization. Preserving these checksums keeps snapshot verification and existing schema tests meaningful. Fresh installation runs this single ordered initialization recipe before serving requests; it does not adopt an unknown/unversioned database. The historical M097 SQLite catalog export remains a characterization artifact, not the current Full baseline.

Schema-only initialization is available in both packaged backends:

```sh
docker compose -p my-lite -f .artifacts/my-lite/docker-compose.yaml run --rm --no-deps lite --Persistence:InitializeOnly=true
# Full needs its PostgreSQL service and initialized databases first.
docker compose -p my-full -f .artifacts/my-full/docker-compose.yaml run --rm --no-deps databridge --Persistence:InitializeOnly=true
```

Fresh Lite defaults are `/data/core.sqlite`, `/data/keys`, `/data/backups`, incoming media under `/data/incoming`, and the packaged search index under `/search`. In packaged Lite, `/data` bind-mounts to the generated installation's local `data/` directory (for example `.artifacts/my-lite/data`); archived media is stored below `data/archives/`. AppHost development defaults are `src/lite-data/` and `src/full-data/`. Lite stores downloads under `archives/`, imports under `incoming/` and the rebuildable Lucene index under `search-index/` within its own root. In a generated Compose installation, the installation's own `data/` is bind-mounted at `/data` and the search index stays in a separate project-scoped volume. Set `FROSTSTREAM_STORAGE_ROOT` to choose another absolute local folder. Explicit database/key paths remain configurable. Full persistent stores remain project-scoped named volumes, with separate backup/bootstrap bind roots per installation.

## Resource defaults

Published Lite has a 4 GiB / 4 CPU backend limit, 128 MiB / 1 CPU frontend limit and 512 MiB / 2 CPU POT limit. Optional ClickHouse has 2 GiB / 2 CPUs; Full PostgreSQL has 2 GiB / 2 CPUs. Backend managed GC is capped at 64% of its container memory (`DOTNET_GCHeapHardLimitPercent=40`, hexadecimal); native allocations, Lucene and FFmpeg share the remaining container budget. Limits include child processes and are ceilings, not measured reservations or guarantees. The Lucene writer remains bounded at 16 MiB by default. Runtime images restart unless stopped; initialization jobs remain one-shot. Modify generated Compose deliberately to suit measured workloads, preserving separate mounts and startup conditions.

Phase 5's Lucene-only measurements remain available. The physical 8 GB / combined-workload acceptance gate remains open; these limits do not substitute for that benchmark. Full's combined operating footprint is not certified for an 8 GB machine.

## Backup ownership

| Data | Owner and recovery policy |
| --- | --- |
| Lite SQLite | In-process snapshot includes application, workflow, inbox/queue, staged objects and encrypted secrets. Keep `<label>.sqlite`, its **complete** `<label>.sqlite.keys/`, and `<label>.sqlite.recovery.json` together. |
| Lite key ring | Data Protection keys under the configured key path are essential. A database alone cannot recover encrypted secrets. Snapshots copy the complete ring, including retired keys. |
| Full PostgreSQL | BackupService/pgBackRest covers the entire physical cluster, including any retained legacy databases. Logical backups cover `froststreamdb`, `rauthydb` and `openfgadb`. Preserve database roles separately. Retain the repository and required archived WAL. |
| Full OpenBao | Each successful core backup has paired `openbao/<label>.raft-snapshot`, KV fallback `.json`, and mandatory `.sha256` sidecars. Raft storage is authoritative; KV fallback does not restore auth, policies or token state. Retain original unseal/recovery material separately (`openbao-bootstrap/init.env` in the generated local profile). |
| Full identity | Escrow private settings, the verified Rauthy config volume, `ENC_KEY_ACTIVE`, every required `ENC_KEYS` key, client credentials, API keys and the database login independently of database backups. |
| Full Data Protection | Preserve the entire `froststream-data-protection-keys` volume. At issuer switch, invalidate only the browser ticket bucket. Version 2 Full cast and podcast credentials require signed-in users to replace feed URLs and reconnect receivers. |
| Media and retained sidecars | Operator owns a separate backup of configured local/network/object storage. SQLite/pgBackRest snapshots do **not** include media bytes, caption sources, thumbnails or chat sidecars. Restore those before derived-index rebuilds. |
| ClickHouse | Operator owns independent chat backup if sidecars are not retained. With all `live_chat.json` and required emote sidecars retained, it can be rebuilt with the application's live-chat backfill. Core database backup does not include ClickHouse volume data. |
| Search | Separate, derived volume. Rebuild from restored records and source sidecars; do not treat a newer retained index as authoritative. |
| NATS and active work | PostgreSQL recovery is not a NATS stream backup. Startup reconciliation settles interrupted download runs; explicitly retry interrupted work after recovery. |

Store a second copy of recovery sets and bootstrap material outside the machine and mounted volumes. Full backup capture is PostgreSQL followed by OpenBao, not a distributed transaction; pause secret-changing operations during a coordinated recovery-point backup when exact cross-store alignment is required. PostgreSQL PITR cannot invent corresponding historical OpenBao secret changes between paired backups.

## Lite offline restore

Stop the backend and preserve the original installation. Mount the snapshot, complete key backup and manifest at their original sibling paths. The command verifies checksums, SQLite integrity/foreign keys and actual secret decryption without generating substitute keys. It copies into private staging, verifies the staged bytes again, invalidates derived search and publishes the database/key directory together. Existing destinations are rejected. An interrupted command can leave a private `.recovery-*` staging directory; never point the application at staging.

```sh
docker compose -p my-lite -f .artifacts/my-lite/docker-compose.yaml stop lite
docker compose -p my-lite -f .artifacts/my-lite/docker-compose.yaml run --rm --no-deps lite \
  --Recovery:Snapshot=/data/backups/LABEL.sqlite --Recovery:VerifyOnly=true
docker compose -p my-lite -f .artifacts/my-lite/docker-compose.yaml run --rm --no-deps lite \
  --Recovery:Snapshot=/data/backups/LABEL.sqlite --Recovery:Destination=/data/recovered
```

Set `Persistence__Sqlite__Path=/data/recovered/core.sqlite` and `Secrets__Local__KeyRingPath=/data/recovered/core.sqlite.keys` in a Compose override for `lite`, then `up -d` with both files. Keep `/search` separate; recovery invalidation forces reconstruction even when that volume is newer. Confirm `/readyz`, `/api/search/status` and expected records. Keep original data and keys until recovery is verified. Cross-machine recovery requires copying the full recovery set and authoritative media, not just reusing the original volume.

## Full offline restore

Use the [paired recovery guide](../../tooling/recovery/RAUTHY_RECOVERY.md) for current backups. For historical pre-switch sets, use the exact archived release, its matching provider, settings, keys and restore instructions in isolation. Rehearse the conversion again before promoting an old set.

Keep BackupService reachable on port 25900 with its private `BACKUP_RESTORE_UI_TOKEN`; the internal API is blocked on that port. The restore UI and its liveness probe work with NATS/PostgreSQL stopped. Use `up -d --no-deps backupservice` to start it independently. Preserve backup roots, bootstrap material, configured service credentials, media and browser keys before restoring.

1. Stop application processes, Rauthy, OpenFGA and PostgreSQL. Keep BackupService and an initialized/unsealed OpenBao available. The coordinator refuses cluster replacement while PostgreSQL is running.
2. Authenticate to the restore wizard. Select a backup or explicit PITR target. A snapshot restore stops at backup consistency, rather than silently applying later WAL; PITR uses the requested timestamp. Verify the selected backup has its paired OpenBao artifacts and checksums.
3. Restore the matching OpenBao Raft snapshot. Keep the original unseal material available; force restore replaces vault storage and token state. If restoring onto newly initialized vault storage, use the original snapshot's unseal keys afterward. Snapshot application is asynchronous; wait for it to finish before unsealing, and retry through temporary startup/seal responses. Use KV-only fallback only with its narrower scope understood.
4. Restore original Rauthy settings and verified configuration, restricted database credentials, Data Protection keys and issuer routes. Start PostgreSQL and verify recovered records in all three databases. Never rerun first-boot provisioning on a recovered provider. Restore media/sidecars from their separate backup policy.
5. Set `Search__RebuildOnStartup=true` on `databridge` in a temporary Compose override (or `SEARCH_REBUILD_ON_STARTUP=true` when generating a recovery profile). Start the stack and wait for search Ready. Remove the override after successful reconstruction so ordinary restarts retain the valid generation.
6. Require successful Rauthy verification, application readiness and expected database and secret values. Compare OpenFGA tuples before login. Check known user GUIDs, ownership, admin access, member denial, refresh, logout and optional chat schema state before reopening.

## Repeatable verification

The Full browser runners create and remove their own disposable projects and volumes. They require Playwright Chromium. Use a separate disposable Lite installation for the named Lite recovery command. Keep real installation volumes out of these tests.

```sh
python3 src/tooling/recovery/verify-baselines.py
dotnet build FrostStream.slnx -m:1
dotnet run --project src/Tests/UnitTests/UnitTests.csproj
python3 src/tooling/rauthy/check_import.py
python3 src/tooling/recovery/check-rauthy-recovery.py
python3 src/tooling/recovery/check-rauthy-recovery.py --converted
python3 src/tooling/recovery/verify-lite-recovery.py .artifacts/disposable-lite --project froststream-phase6-lite --output /tmp/lite-recovery.json
```

See [current validation](../verification/current-validation.md) for the latest scope and limitations.

## Historical installation verification

Verified: solution build; 621 unit tests with real PostgreSQL enabled; 3 Lite workflow tests; 55 final deployment tests; packaged Lite snapshot/key-ring recovery; packaged Full physical PostgreSQL and paired OpenBao recovery; empty-volume vault restoration with original unseal material and application token; both editions with live chat on/off; normal Full restart; optional chat failure and recovery; real POT ping and ClickHouse schema v1; baseline/source/boundary checks. The sole source/API inventory change is the new integration-status route and was explicitly reviewed and captured.

See the checked-in result JSON for the exact verification scope. External HTTPS identity/login, browser restore-wizard interaction, independent ClickHouse/media backup restoration and the physical 8 GB workload benchmark are separate acceptance areas.
