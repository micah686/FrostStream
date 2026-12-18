# Architecture and installation checks

[Maintainer tooling](../../tooling/README.md) lists the current commands. The architecture verifier checks the reviewed project and API inventory, host ownership, transitive edition dependencies, shared source and the restored Lite package graph. The tests in `test_boundaries.py` and `test_verify.py` exercise invalid graphs and source files.

Use a unique Compose project and fresh private directory for each installation. The installation verifier removes its containers and retains volumes.

```sh
python3 src/tooling/installation/verify-install.py Lite
python3 src/tooling/installation/verify-install.py Full
python3 src/tooling/installation/verify-install.py Lite --live-chat
python3 src/tooling/installation/verify-install.py Full --live-chat
# Standalone Compose against a Podman API socket:
python3 src/tooling/installation/verify-install.py Full --compose-executable /path/to/docker-compose
```

The cleanup removes the PostgreSQL historical migration code/SDK/runner, SQLite opt-in selector, backup/Typesense configuration aliases, legacy OpenBao bootstrap adoption, Full single-user branches, compatibility auth helper, stale assembly naming and temporary Typesense documentation. Storage HTTP fixtures now use explicit Full identity configuration, controlled signed JWTs and real OpenFGA. Lite administrator seeding is a synchronous initialization step with no Full/no-op background-service mode. Legitimate idempotent module markers and frozen schema capture metadata remain.

Resource acceptance on the specified physical 8 GB reference machine, real Authentik browser login and external HTTPS certification remain separate acceptance work. Existing larger-machine search measurements and controlled identity tests must not be presented as that evidence.

## Verification on 2026-10-11

The solution builds with zero errors and two existing Aspire CLI bundle warnings. All 629 unit tests (real PostgreSQL/Typesense enabled), 88 integration tests and 27 architecture violation tests pass. Frontend access (5) and backup (2) tests, type checks (zero diagnostics) and production build pass. Fresh Lite/Full packages pass with live chat off/on: 3/19/4/20 services respectively. Frozen schema checksums and the reviewed API inventory pass unchanged; the dependency inventory removes only the three FluentMigrator package pins/references.

The final backend runs were sequential with four concurrent tests per suite. An earlier run alongside container builds hit a search RPC timeout and a rootless Podman port collision; the complete final reruns passed. CI uses the same concurrency bound. [Machine-readable evidence](../verification/evidence/phase-7-verification-results.json) records results and scope. Recovery procedures were validated in Phase 6; this phase validates fresh installation and boundary cleanup. Hosted GitHub Actions execution awaits the next push/PR.
