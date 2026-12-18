# Full and Lite verification — December 16, 2026

These results came from disposable installations. See [deployment](../../AppHost/Full/Security/DEPLOYMENT.md) and [recovery](../../AppHost/Full/Security/RECOVERY.md) for current commands.

| Gate | Evidence and scope |
| --- | --- |
| Packaged Full | The fresh installation checked browser login, directory lookup, catalog access, private playlist isolation, refresh and logout. |
| Restore | Deep verification covers logical dumps and a physical PostgreSQL restore. The separate recovery project checks the paired OpenBao snapshot, original keys, user GUIDs, grants, login and demotion. It rejects missing encryption keys. |
| Deployment and Lite | Disposable HTTP and HTTPS identity deployments checked restart, credential handling and certificate trust. A separate three-service Lite package served the frontend, local Admin session and SQLite capabilities with no identity provider. The smoke test used a disposable data volume. |
| Automated tests | .NET 11 build passed with NU1903 warnings for `Microsoft.Bcl.Cryptography` 10.0.2. All 704 unit tests passed. Of 105 integration tests, 104 passed and the real NFS export test was skipped. Backup bundle checks, 29 architecture tests, 14 installation tests, SQL fingerprints and provider and composition boundary checks passed. Full rejects prior cast and podcast tokens with unchanged keys. Lite retains the old formats. |

The rehearsal waits for OpenFGA provisioning before recording grants. The packaged OpenBao bootstrap waits for authenticated access after unseal because the Raft leader may still be unavailable. An isolated reproduction failed twice in six attempts before that change and passed all six attempts afterward.

# Historical Phase 0 gate verification — 2026-10-11

## Lite local storage path

Lite's AppHost development default is the visible `data/` folder at the checkout root. Packaged Lite previously declared `/data` as a project-scoped named volume even though the generator created `<installation>/data`, leaving that visible folder unused. The AppHost now bind-mounts the configured `FROSTSTREAM_STORAGE_ROOT` at `/data`; the generated package resolves it to `<installation>/data`. A fresh profile rendered `LITE_BINDMOUNT_0` to that exact absolute path, passed the package checker, and a container write/remove probe confirmed host-visible write access. `data/archives/` contains downloaded originals; `data/incoming/` is the import staging folder. SQLite and backups also live under `data/`; development Lucene data is `data/search-index/`, while packaged Compose keeps it separately mounted at `/search`.

This change applies to newly generated Compose profiles. Existing Compose files still mount their old named volume. Existing installation data must be copied from that volume into its matching installation `data/` folder before switching its Compose file, so SQLite, keys, backups and archived media stay together. Retained Phase 0/6/7 Lite volumes inspected during this check contained SQLite/application files and no `.mp4`, `.mkv` or `.webm` videos. No retained volume was modified or removed.

Standard Full startup **passes with Docker Compose 5.6.0 against the rootless Podman API**. The normal `up -d --build` command started a new project with new named volumes and separate backup/bootstrap bind directories. All 15 long-lived services ran, the four initializers exited zero, and all five explicit health checks were healthy. Frontend/API capabilities, search readiness, real two-user Authentik OIDC sessions, private-playlist isolation and logout/revocation passed. No dependency removal, `--in-pod=false`, or ordered single-service startup was used. Docker Engine itself is unavailable and was not tested.

The installed `docker compose` command still invokes podman-compose 1.6.0. Its standard startup reproduced the completed-initializer/native dependency failure and stalled. That owned startup process was terminated after the failure; its runner removed the disposable containers and retained volumes. This provider remains incompatible with the standard package.

Distributed media **fails the complete gate**. A real local HTTP source was acquired by production yt-dlp through Worker, NATS and DataBridge. A different video exercised incoming scan, user metadata, inclusion, FFprobe and commit/finalize. Both original files matched SHA-256 and returned correct 16-byte HTTP 206 ranges. Download completion took 5.03 seconds; fresh import took 6.12 seconds. Original-plus-range request pairs took 32.53 and 38.11 ms for the 2,257,003-byte and 2,716,046-byte fixtures. These are single fixture observations, not latency distributions or browser decoding measurements.

HLS generation failed for both videos. MediaProcessor's `MediaProcessorStorageClient` sends no service credentials to `/api/internal/media-storage/...`; `MediaStorageTransferController` declares no authorization policy and falls under `AuthPolicies`' deny-all fallback. Actual MediaProcessor source fetches returned HTTP 401. No authentication bypass was introduced. Successful sustained transcoding and combined download/transcode/index acceptance cannot be measured through this broken path; the required 60-minute combined workload was not run.

The media checker now polls for asynchronous durable job persistence, records original/range evidence, independently checks import after an HLS failure, and checks rendition state before repeating a manifest request. Repeated manifest requests can reset a failed rendition to pending, concealing the failure. Earlier fixture attempts used identical download/import bytes and correctly exercised content deduplication; the final fresh import uses a distinct file and source identity.

Large-corpus measurement uses the deterministic Phase 5 synthetic Lucene fixture: 10,000 media, 100,000 captions and 250,000 comments. It does not seed Full's PostgreSQL/Typesense pipeline or the hash-pinned Phase 0 JSONL fixture. The expanded test measures 20 searches after advisory index-data eviction and can hold the initialized index idle for 900 seconds. Advisory `POSIX_FADV_DONTNEED` is not proof of fully cold filesystem/metadata caches; service initialization occurs before query timing. Full corpus ingestion, verified cold-cache latency and successful combined workloads remain open. See the machine-readable verification evidence for measured values.

The expanded benchmark passed (one opt-in test, 16 minutes 23 seconds). [Machine-readable measurements](evidence/current-corpus-measurement.json):

| Measurement | Observed |
| --- | --- |
| Full synthetic indexing | 18.59 seconds |
| Single incremental committed upsert | 3.43 ms |
| Warm search P50 / P95 / P99 (100 requests) | 2.56 / 2.80 / 3.69 ms |
| Advisory-eviction search P50 / P95 / P99 (20 reopens) | 1.32 / 3.02 / 4.38 ms |
| Initialized-index idle (900 seconds) | 0.118 process CPU seconds; 0.0131% of one core |
| Peak test-process RSS | 264.53 MiB |
| Index size | 40.04 MiB |

Cold-labelled queries exclude reopening/initialization; the 3.07-second reopen observation is separate. The lower query times after reopening reinforce why these samples must not be presented as proven cold end-to-end latency. The idle sample includes test-runner background activity, not Full containers.

The development host has 16 logical CPUs and approximately 30.46 GiB RAM. Container accounting includes child processes; host cache/available memory is sampled separately and is not attributed exclusively to FrostStream. These results do not certify the physical 8 GB gate. The container interval includes media checks followed by inactivity, so it is an activity sample rather than a clean 15-minute full-system idle acceptance run. Optional ClickHouse is disabled.

The 900.04-second container interval collected 180 samples: peak aggregate container memory was 2.63 GiB, minimum host available memory was 12.24 GiB, and host `Cached` ranged from 8.97 to 11.61 GiB. Cumulative container CPU increased by 58.92 seconds (6.55% of one core averaged across this mixed interval). Lifetime-average CPU percentages from Podman were not used for this calculation. No successful transcode ran, so this does not characterize FFmpeg load. [Resource summary](evidence/current-resource-measurement.json), [startup evidence](evidence/standard-compose-verification.json), and [media evidence](evidence/full-media-verification.json) are committed without credentials; raw samples remain ignored.


The media checker exits nonzero when either HLS check fails, while retaining the successful independent checks and cleaning up browser identities/playlists. Fixture media/storage records remain in the disposable installation for inspection. Raw private build/start logs and resource samples remain under ignored `.artifacts/` or `/tmp/`.

After verification, the owned Full stack and fixture HTTP server were stopped. Compose containers were removed without deleting named volumes or bind data. Source architecture verification, the benchmark build/test, JavaScript/Python syntax checks and scoped whitespace checks passed. The Full media checkpoint deliberately remains nonzero because of the observed HLS failures.
