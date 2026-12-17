# FrostStream architecture

Run commands from the repository root. Projects, verification scripts and operating guides are under `src/`.

Shared contracts, core, persistence and application modules implement product behavior once. Lite composes those modules in one executable with SQLite, durable local messaging, encrypted local secrets, local administrator identity and embedded Lucene. Full composes separate executable hosts with PostgreSQL, NATS, OpenBao, Rauthy, OpenFGA and Typesense. ClickHouse is optional in both compositions. Shared code references provider-neutral contracts. Executable hosts select edition adapters.

**Existing Full installations** need the [cutover and rollback procedure](src/tooling/rauthy/CUTOVER.md) before switching issuers. Preserve the reviewed subject mapping, existing grants, private data and recovery keys. Plan for new sign-ins, podcast subscription URLs and cast connections. For a new installation see [Full deployment](src/tooling/rauthy/DEPLOYMENT.md) and [Full security](src/AppHost/Full/Security/README.md).

| Directory | Responsibility |
| --- | --- |
| `src/Shared/Contracts` | Implementation-independent application contracts |
| `src/Shared/Core` | Common domain, messaging, identity and search abstractions |
| `src/Shared/Persistence` | EF model, repositories, query catalog and schema resources |
| `src/Shared/Modules` | Reusable API, DataBridge, Worker, MediaProcessor and Scheduler libraries |
| `src/AppHost/Lite/Infrastructure` | SQLite, local transport/secrets/identity/recovery and Lucene adapters |
| `src/AppHost/Lite/Backend` | Single-process composition and ordered lifecycle |
| `src/AppHost/Full/Infrastructure`, `src/AppHost/Full/Security` | Full transport/secrets, PostgreSQL and identity adapters |
| `src/AppHost/Full/Hosts` | Thin executable composition roots |
| `src/Shared/Integrations/Typesense` | Full DataBridge's isolated search adapter |
| `src/Frontend` | One capability-driven UI for both editions |

`Deployment:Mode` is resolved at startup. Lite owns SQLite and Full owns PostgreSQL. The former `Persistence:Sqlite:Enabled` opt-in is rejected. Full rejects former single-user switches, including false values. Full security belongs only to the WebAPI host. Typesense belongs only to Full DataBridge. Libraries cannot reference executable hosts, shared code cannot depend on edition implementations, and Lite's restored package graph cannot contain Full SDKs. Module registration markers enforce idempotent registration and are part of the lifecycle contract.

Use .NET 11, Node 22 or newer, pnpm 10.28.1, Python 3.10+, FFmpeg/FFprobe and a Docker-compatible engine. Package generation also needs Aspire CLI 13.4.6 and `python3 -m pip install -r src/tooling/installation/requirements.txt`. For rootless Podman, configure `DOCKER_HOST` for its API socket and `TESTCONTAINERS_RYUK_DISABLED=true`. Full installation checks require Docker Compose with working completed-job dependencies.

AppHost development data lives under `src/lite-data/` and `src/full-data/`. Lite keeps downloads in `archives/`, imports in `incoming/` and Lucene in `search-index/` under its data directory. Set `FROSTSTREAM_STORAGE_ROOT` to override either default. Packaged installs use their own local data directory.

```sh
dotnet build FrostStream.slnx -m:1
python3 src/tooling/architecture/verify.py
python3 src/tooling/architecture/test_verify.py
python3 src/tooling/architecture/test_provider_boundaries.py
python3 src/tooling/architecture/test_final_boundaries.py
python3 src/tooling/architecture/verify-provider-boundaries.py --require-restored
python3 src/tooling/architecture/verify-final-boundaries.py --require-restored
python3 -m unittest discover -s src/tooling/rauthy
python3 src/tooling/recovery/verify-baselines.py
dotnet run --no-build --project src/Tests/UnitTests/UnitTests.csproj -- --maximum-parallel-tests 4
dotnet run --no-build --project src/Tests/IntegrationTests/IntegrationTests/IntegrationTests.csproj -- --maximum-parallel-tests 4
cd src/Frontend
pnpm install --frozen-lockfile
pnpm test:access
pnpm test:backups
pnpm check
pnpm build
```

The backend suites exercise real local storage/workflows/search, NATS, PostgreSQL and OpenFGA. Set `FROSTSTREAM_TEST_POSTGRES` to a disposable administrator connection string and `FROSTSTREAM_TEST_TYPESENSE` to a disposable Typesense URL with key `phase4-test-key` to enable the extra cross-provider contracts. Full HTTP tests use controlled JWT signing with real OpenFGA. For real browser login, converted users, session invalidation and isolated restore, run the [Full recovery checks](src/tooling/recovery/RAUTHY_RECOVERY.md). Test the actual HTTPS routes separately.

To find code that needs more tests, pass `--coverage --coverage-output-format cobertura` to either .NET test command. For example, `dotnet run --no-build --project src/Tests/UnitTests/UnitTests.csproj -- --maximum-parallel-tests 4 --results-directory TestResults/unit --coverage --coverage-output TestResults/unit/coverage.cobertura.xml --coverage-output-format cobertura` writes a Cobertura report with per-file and per-line coverage. GitHub Actions generates HTML coverage reports separately for Full and Lite integration tests with ReportGenerator; download `coverage-report-Full` or `coverage-report-Lite` and open `index.html`. The raw Cobertura files remain available in `integration-results-Full` and `integration-results-Lite`, and the per-run summary is added to the GitHub Actions job summary. Coverage is diagnostic and does not currently enforce a minimum percentage.

See [installation and recovery](src/docs/implementation-history/installation-recovery.md), [search durability and resource evidence](src/docs/implementation-history/embedded-lite-search.md), [current validation](src/docs/verification/current-validation.md) and [final boundary enforcement](src/docs/implementation-history/final-boundaries.md). Historical reports retain earlier measurements and provider names. Existing Full conversions support only the documented checksummed baseline.
