# Replace Authentik with Rauthy in FrostStream Full

**Status** — Phases 1–6 are implemented for Rauthy 0.38.3. The [cutover runbook](src/tooling/rauthy/CUTOVER.md) and [validation notes](src/docs/verification/current-validation.md) distinguish disposable rehearsals from the sign-off required for each existing installation.

**Target** — Full runs one Rauthy service against a dedicated `rauthydb` on its existing PostgreSQL cluster. The Full WebAPI remains the OpenID Connect (OIDC) client and owns browser sessions. OpenFGA continues to authorize requests. Lite keeps its local administrator, SQLite schema and current package graph.

**Critical decision** — Keep FrostStream user identities stable across the provider change. The previous Authentik blueprint used Authentik user UUIDs as OIDC subjects. Replacing those values with Rauthy IDs would separate users from private data, secrets and grants. Prove the identity mapping and a restore on a disposable copy before switching any existing installation.

## 1. Prove the provider contract first

**Passed on December 14, 2026.** The [fixture](src/tooling/rauthy/fixture.py) pins the reviewed [Rauthy 0.38.3 release](https://github.com/sebadob/rauthy/releases/tag/v0.38.3) to `ghcr.io/sebadob/rauthy:0.38.3@sha256:f49977b946078400e6e112cfea020d4d242b8fa6f99661dd7e9eef63cf36f69d`. It starts private PostgreSQL and Rauthy containers. The [runner](src/tooling/rauthy/run.py) starts NATS JetStream for the real BFF ticket store. All services use random loopback ports or a private Docker network. Credentials are generated for each run.

### Reproduce the check

Use a local Docker engine, .NET 11, Python 3.10+, Node 22+ and pnpm. Run from the repository root. The first two commands install the frontend's locked dependencies and Playwright browser if needed.

```sh
pnpm --dir src/Frontend install --frozen-lockfile
pnpm --dir src/Frontend exec playwright install chromium --only-shell
python3 src/tooling/rauthy/run.py
```

The runner builds the [test host](src/Tests/RauthyContract/Program.cs), runs [Chromium](src/tooling/rauthy/browser.mjs) and waits for real token expiry. A successful run ends with `PASS expired access token rejected` and exit code 0. Allow roughly two minutes after image pulls. The runner removes its containers, network and temporary configuration on exit. Keep browser tracing and HTTP debug logging disabled because callback and logout URLs contain sensitive values.

### Verified contract

The [server-side assertions](src/Tests/RauthyContract/ProviderContract.cs) compare real signed tokens, discovery, UserInfo and bearer responses in memory. The browser checks a distinct fixture mapping for an admin, a member and a user without groups. A fourth sign-in without the groups scope must fail.

| Area | Observation and implementation consequence |
| --- | --- |
| Issuer | The exact issuer ends in **`/auth/v1/`**, including the trailing slash. WebAPI fetched discovery and JWKS. Authorization, token, UserInfo, signing keys and logout resolve below that issuer at `oidc/authorize`, `oidc/token`, `oidc/userinfo`, `oidc/certs` and `oidc/logout`. |
| Client | Confidential `froststream-bff` succeeds with code flow, S256 PKCE, query response mode and `client_secret_post`. The exact callback is `<origin>/auth/callback` and the post-logout return is `<origin>/`. The browser sent the Lax correlation and nonce cookies on the GET callback. |
| Audience and purpose | Set [`default_aud`](https://sebadob.github.io/rauthy/work/resource_indicators.html) via the client API after bootstrap and verify it by reading the client back. Both JWTs use RS256 and `azp=froststream-bff`. Access tokens have payload `typ=Bearer` and both `froststream-api` and `froststream-bff` audiences. ID tokens have `typ=Id` and only the client audience. Requiring the API audience yielded 200 for access tokens and 401 for ID tokens before and after refresh. |
| Identity | Directory ID, both JWT subjects and UserInfo `id` and `sub` match. The API profile exposes the mapped FrostStream subject. With `openid profile email groups`, the access token contains email but lacks `name` and `preferred_username`. The ID token and UserInfo carry both profile fields for the fixtures. Full enriches the profile using subject-checked UserInfo. |
| Membership | Bootstrap an ungrouped account with `groups: null`. With the scope granted, empty membership appears as `[""]` in the access token and `[]` in the ID token and UserInfo. This also occurs after removing the member's last group and refreshing. Filter blank entries. Without the scope all three omit the claim. Treat that as unknown membership. |
| Refresh | Enabling the refresh grant issued rotating refresh tokens without `offline_access`. The fixture uses a 75-second access lifetime and a [65-second refresh validity lead](https://sebadob.github.io/rauthy/config/config.html). The BFF's 60-second lead falls after `nbf`. Two concurrent requests per session used the same renewed access token. The original expired bearer returned 401. |
| Revocation and logout | Revoking the member's provider sessions caused 401 on the next refresh attempt. This does not establish immediate revocation of stateless bearer tokens. CSRF-protected local logout cleared access. Following the [provider logout](https://sebadob.github.io/rauthy/work/logout.html) URL with the ID token hint returned to the exact origin and required authentication again. |

**Scope of proof.** The host calls `AddFullSecurity` and uses the actual ASP.NET controllers, OIDC, cookie, refresh and JWT handlers. Full now requests `openid profile email groups`, uses query response mode, disables pushed authorization and requires the API audience. The production handlers check RS256, token purpose, client and subject with zero bearer clock skew. The test host substitutes identity bindings and session synchronization. It uses real UserInfo and read-only directory requests. The phase 3 checks cover HTTPS and proxy routing separately.

## 2. Preserve identities and ownership

- [x] Rename the CLR property `AuthentikSubjectId` to `SubjectId` in [FrostStreamUserEntity](src/Shared/Persistence/Database/FrostStreamUserEntity.cs), [its EF mapping](src/Shared/Persistence/Data/FrostStreamUserConfiguration.cs), DataBridge session and notification consumers, the notification dispatcher, Lite seeder and tests. Keep the physical `authentik_subject_id` column and index as compatibility names. Leave both checksummed SQL baselines and the SQLite seed manifest byte-for-byte intact.
- [x] Add a Full-only identity map in `froststreamdb` using the existing transactional, additive DDL in [PostgresSchemaInitializer](src/AppHost/Full/Infrastructure/Postgres/Postgres/PostgresSchemaInitializer.cs). Enforce unique, case-sensitive `(issuer, external_sub)` and unique FrostStream subject. Resolve in both directions through DataBridge using provider-neutral messages. Keep SQL out of WebAPI.
- [x] On fresh installs, atomically allocate a stable UUID subject for each new identity. Use the same resolver for directory grants before first login and for concurrent sign-ins. For existing users, bind the verified Rauthy identity to the **original subject** and retain the separate local user GUID. Never infer links from names, email addresses or a fallback display claim. An unavailable resolver must fail closed.
- [x] Build a one-time, dry-run-first import for installations with a supported FrostStream baseline. Inventory Authentik UUIDs, enabled state, groups, local users, direct grants, policy principals and configured owner subjects. Include users granted access before first login. Provision Rauthy accounts, verify their actual subjects and review a one-to-one mapping. Block duplicate, conflicting or unresolved active bindings. Keep disabled accounts disabled and document orphaned records. Disable automatic creation during import. Repeating the import must leave IDs and grants unchanged.
- [x] Compare access before and after import for playlists, notes, likes, watch state, download settings, cookie profiles, notification preferences, [OpenBao user paths](src/Shared/Core/Secrets/SecretPaths.cs) and OpenFGA tuples. Test two different owners in both directions. Neither private objects nor secrets should need rekeying.

See the [conversion runbook](src/tooling/rauthy/IMPORT.md) and [disposable rehearsal](src/tooling/rauthy/check_import.py). The rehearsal used synthetic paginated Authentik responses, controlled claims, the DataBridge consumers over an in-process bus, and real PostgreSQL, Rauthy, OpenBao and OpenFGA. It passed with 16 concurrent sign-ins, two administrators, a pre-login grant, a disabled account and two applications of the same review. The [Full resolver](src/AppHost/Full/Security/Auth/IdentityResolver.cs) now supplies both the token and directory adapters.

Fresh installations skip the import. The existing installer creates new installations only. Keep conversion separate from `package.py` and continue rejecting unknown database baselines.

## 3. Replace the Full deployment

**Implemented on December 14, 2026.** [StartRauthy](src/AppHost/Full/AppHostFull/StartRauthy.cs) defines a shared Aspire and Compose graph. See the [deployment guide](src/tooling/rauthy/DEPLOYMENT.md) for private settings and recovery. Run `python3 src/tooling/rauthy/check_deployment.py` to test generated packages, interrupted provisioning, restart after operator demotion and HTTPS behind a trusted proxy. A separate disposable Full build started WebAPI and its dependencies and confirmed the login redirect on a custom port. The browser contract uses the isolated test host.

- [x] Replace `StartAuthentik.cs` and `AuthentikResources` with `StartRauthy.cs` and `RauthyResources`. Update `Program.cs`, `Helpers.cs` and `StartServices.cs`. Remove the Authentik worker, server, blueprint, logo mount, `ak healthcheck`, signing-key override and old issuer paths. Reapply supported FrostStream branding through Rauthy client settings.
- [x] In `StartPostgres.cs`, replace `authentikdb` in both the Aspire database registration and the Compose `postgres-init` loop. Create a dedicated database role, set `database.hiqlite = false` and supply the [PostgreSQL settings](https://sebadob.github.io/rauthy/config/config.html). For conversion, create a separate empty database and retain the old one through rollback.
- [x] Order startup as PostgreSQL healthy → database initialization complete → Rauthy healthy → provisioning verified → WebAPI. Probe `/auth/v1/health` and independently check discovery, usable signing keys and client/group configuration. Use a probe supported by the pinned image or a one-shot checker. Exercise cold starts, partial provisioning and restarts.
- [x] Generate private [bootstrap files](https://sebadob.github.io/rauthy/config/bootstrap.html) for the client and groups. Provision `admins`, `users`, `viewers`, `owner` and any additional groups in use. Explicitly assign a designated FrostStream operator to `admins`. Keep Rauthy administration separate. Disable public signup by default. Use first-boot credentials only for setup. Reconcile managed client/group configuration on restart without resetting passwords, memberships or keys.

### Configuration changes

| Previous inputs | Full settings |
| --- | --- |
| `PORT_AUTHENTIK`, `AUTHENTIK_IMAGE_TAG` | `PORT_RAUTHY` (keep 25100 locally) and one reviewed image pin used by the actual container |
| `AUTHENTIK_AUTHORITY`, `AUTHENTIK_PUBLIC_AUTHORITY` | `RAUTHY_AUTHORITY` for the canonical issuer. Derive Rauthy’s public host and WebAPI’s `Auth:Authority` and `Auth:PublicAuthority` from it. |
| `AUTHENTIK_CLIENT_ID`, `AUTHENTIK_CLIENT_SECRET`, `AUTHENTIK_API_AUDIENCE` | `RAUTHY_CLIENT_ID`, fresh `RAUTHY_CLIENT_SECRET`, `AUTH_API_AUDIENCE`. Keep the WebAPI `Auth:*` contract and align `AUTH_SCOPES` with step 1. |
| Bootstrap email, password and shared admin token | Separate `RAUTHY_ADMIN_EMAIL`, `RAUTHY_ADMIN_PASSWORD`, short-lived provisioning credential and read-only `RAUTHY_DIRECTORY_API_KEY`. Only the directory key and OIDC client secret reach WebAPI. |
| `AUTHENTIK_SECRET_KEY`, `AUTHENTIK_SIGNING_KEY_NAME` | Generate new [Rauthy encryption keys](https://sebadob.github.io/rauthy/config/encryption.html) and active key ID. Keep signing keys under Rauthy management. |

- [x] Update `AppHostHardening.cs`, `Ports.cs`, `SharedHostHelpers.cs` and `aspire-development.env` in both [Shared/Hosting/AppHostCommon](src/Shared/Hosting/AppHostCommon) and [AppHost/Libs/AppHostCommon](src/AppHost/Libs/AppHostCommon). Remove obsolete provider references from `DeploymentOptions.cs`. Keep Full's single-user override rejection and Lite's independence.
- [x] For Compose, route the public issuer to a reachable endpoint inside the network. In loopback development, use an explicit backchannel transport mapping if necessary. Rewriting browser URLs alone leaves discovery and refresh broken when `localhost` points at WebAPI. Test custom ports, HTTPS, trusted proxy ranges, secure cookies and certificate validation. Require HTTPS in production.
- [x] Update `package.py` and `prepare-environment.py` to generate secrets once per install. Explicitly format `ENC_KEYS` as key ID plus slash plus base64 of 32 random bytes and set `ENC_KEY_ACTIVE`. Test literal dollar signs in API keys through Compose interpolation. Keep private inputs out of source control, publish logs, frontend configuration and diagnostics.

## 4. Connect authentication, directory and authorization

**Implemented on December 15, 2026.** See [Full security](src/AppHost/Full/Security/README.md) for the identity checks and the directory limits. Verified the generated OpenAPI schema on the pinned 0.38.3 image. A disposable Full package with WebAPI and its dependencies returned the same mapped UUID from browser login and the administrator directory lookup.

The [browser contract](src/tooling/rauthy/run.py) exercises membership removal before refresh, a transient refresh failure, concurrent rotation, revocation, missing scope, CSRF, provider and offline logout, ticket replay and expiry. The [HTTP integration tests](src/Tests/IntegrationTests/IntegrationTests/Auth/MultiUserHttpAuthTests.cs) use controlled signed tokens and a real OpenFGA store, including a repeated bearer after demotion. Run both from the repository root.

```sh
python3 src/tooling/rauthy/run.py
dotnet run --project src/Tests/IntegrationTests/IntegrationTests -- --treenode-filter '/*/IntegrationTests.Auth/*/*' --maximum-parallel-tests 2
```

- [x] Update `FrostStreamAuthOptions`, `WebApiHardening` and `SecurityRegistration` together. Replace the hard-coded `offline_access` check and dual-audience fallback with the proven contract. Validate issuer, signature, lifetime, token purpose, client, audience and raw subject before mapping. Reject the old issuer.
- [x] Share principal construction between JWT bearer validation and `AccessTokenValidator`. The latter calls token handlers directly and replaces the ID-token principal on login. Apply the same mapping on stored-ticket validation and refresh. Keep the original issuer/subject for protocol checks and expose the stable FrostStream subject to application code. Reject subject changes during refresh.
- [x] Normalize group names to distinct `groups` claims. Never turn Rauthy roles into FrostStream grants. If the access token lacks required claims, use a server-side UserInfo lookup bound to the same raw subject, including for bearer clients. Fail closed on indeterminate membership. Preserve profile fields across refresh without relying on an ID token alone.
- [x] In `BffSessionRefreshService`, test concurrent refresh under the NATS lease, rotated credentials, terminal provider errors and transient outages. Keep opaque cookies, CSRF protection, local return-path checks and the session lifetime cap. Keep the [frontend](src/Frontend/src/lib/api/http.ts) on the existing `/auth/login`, `/auth/logout` and `/api/auth/*` contracts. Preserve `BrowserAuthController` logout with `id_token_hint`, registered return URL and local ticket removal even if discovery is down. Redact logout URLs in logs.
- [x] Replace `AuthentikDirectoryService` and its DI/options with a Rauthy adapter for [IDirectoryService](src/Shared/Modules/Api/Auth/BundleManagement.cs). Confirm search, pagination and lookup endpoints against the pinned [OpenAPI schema](https://sebadob.github.io/rauthy/swagger.html). Use [API-key authentication](https://sebadob.github.io/rauthy/work/api_keys.html) with only required user/group read access. Keep `GET /api/global/access-control/directory`, bounded autocomplete, reverse name resolution, valid group IDs, manual entry and graceful empty results on directory failure. Update `AccessControlController` and [admin UI](src/Frontend/src/routes/admin/access-control/+page.svelte).
- [x] Verify `OpenFgaProvisioner` grants `capability_group:all` to the configured admin group and explicit `OPENFGA_BOOTSTRAP_OWNER_SUB` subjects. Other group names confer only configured grants. Address warning-only failures in `SessionSynchronizationService` and `OpenFgaTupleWriter`. Read all pages, reconcile additions and removals, and block privileged access if membership cannot be established. Test bearer-only users and stale tokens after demotion.

## 5. Package, restore and verify

**Verified on December 15, 2026.** The [recovery rehearsal](src/tooling/recovery/RAUTHY_RECOVERY.md) uses disposable Compose projects. Both logical and pgBackRest deep verification passed. The isolated physical restore recovered the original user GUIDs, subjects, private playlists, OpenFGA grants and paired OpenBao secret. Missing encryption material failed before startup. The source retained its post-backup changes during rollback. A separate import rehearsal exercised the reviewed conversion twice. The browser contract verified live signing-key rotation. The packaged Lite frontend returned the local administrator and SQLite capabilities.

The solution build, SQL fingerprints, provider boundaries, frontend tests, type check and production build passed. All 703 unit tests passed. Of 105 integration tests, 104 passed and the host-dependent NFS export test was skipped. The build reported NU1903 for Microsoft.Bcl.Cryptography 10.0.2. The optional distributed media workflow was outside this rehearsal.

- [x] Fix stale paths before relying on package checks. Under [src/tooling/installation](src/tooling/installation), point `package.py` at `src/AppHost/{Full/AppHostFull,Lite/AppHostLite}` projects and the relocated Lite template. Check Docker build contexts, bind sources and `check-compose.py` against generated output. Fix the Full path in `src/tooling/recovery/verify-baselines.py` without changing hashes. Update `src/tooling/architecture/verify.py` and `verify-provider-boundaries.py` to distinguish the actual Aspire hosts from other projects under `src/AppHost/` and inspect the relocated Lite assets and Full security references.
- [x] Update [BackupServiceOptions.ExpectedDatabases](src/AppHost/Full/Hosts/BackupService/BackupServiceOptions.cs) (also linked by BackupServiceNew) and [BackupsSection.svelte](src/Frontend/src/lib/components/admin/BackupsSection.svelte). Verify logical dumps, pgBackRest restore and deep checks for `froststreamdb`, `rauthydb` and `openfgadb`. Escrow all required encryption keys, private installation settings, OpenBao recovery material and Data Protection keys separately. Restore into isolation and prove login, existing ownership and grants.
- [x] Update `check-package.py` to require Rauthy in Full and reject Authentik services, images, mounts and environment variables. Verify Lite packages contain neither provider. Replace `check-authentik.mjs` with `check-rauthy.mjs` using disposable fixture credentials, Rauthy login selectors and cleanup. Keep `check-full-media.mjs` coverage.
- [x] Update `WebApiHardeningTests`, `ModuleCompositionTests`, `StorageStackFixture`, `MultiUserHttpAuthTests`, DataBridge, OpenFGA and persistence fixtures. Keep controlled JWT tests alongside real browser coverage. Add the following release checks.

| Scenario | Required evidence |
| --- | --- |
| Fresh Full and restart | First operator can administer access. Ordinary users cannot. After restart, login, refresh, directory search and existing grants work. Removing either a direct or group grant denies the next authorized operation once reconciliation completes. |
| Negative cases | Reject wrong issuer/audience, ID token, bad signature, expired token, missing subject, invalid CSRF and replayed logout cookie. After provider logout the browser must authenticate again. Test signing-key rotation. |
| Converted Full | Same GUIDs and subjects, no duplicate users, preserved grants and secrets. Two admins still cannot access one another's private playlists. A demoted user loses access. |
| Lite and recovery | Local admin and SQLite still work. Full restore passes with escrowed keys. Missing keys produce an actionable failure. Rollback rehearsal succeeds. |

Run from the repository root after the path fixes. Use disposable infrastructure for integration and browser tests.

```sh
dotnet build FrostStream.slnx -m:1
python3 src/tooling/recovery/verify-baselines.py
python3 src/tooling/architecture/verify.py
python3 -m unittest discover -s src/tooling/architecture
python3 -m unittest discover -s src/tooling/installation
python3 src/tooling/architecture/verify-provider-boundaries.py --require-restored
dotnet run --no-build --project src/Tests/UnitTests/UnitTests.csproj -- --maximum-parallel-tests 4
dotnet run --no-build --project src/Tests/IntegrationTests/IntegrationTests/IntegrationTests.csproj -- --maximum-parallel-tests 4
pnpm --dir src/Frontend test:access
pnpm --dir src/Frontend test:backups
pnpm --dir src/Frontend check
pnpm --dir src/Frontend build
dotnet run --project src/Tests/BackupBundleTests
python3 src/tooling/rauthy/check_deployment.py
python3 src/tooling/rauthy/check_import.py
python3 src/tooling/rauthy/run.py
python3 src/tooling/recovery/check-rauthy-recovery.py
```

## 6. Cut over existing installations and retire Authentik

**Implemented December 16, 2026.** The [operator procedure](src/tooling/rauthy/CUTOVER.md) covers the maintenance window, final reviewed inventory, isolated provider bootstrap and [offline reconciliation](src/tooling/rauthy/cutover.py). The Full WebAPI supplies scoped browser-session invalidation and versions its browser and media credentials. Run the [recovery checks](src/tooling/recovery/RAUTHY_RECOVERY.md) for both fresh and converted packages. Installation-specific notification, switch, acceptance and eventual retirement remain operator decisions.

1. **Rehearse.** Restore a copy with the old release. Run the import and all acceptance checks. Arrange password setup, MFA/passkey re-enrollment, account recovery and an independently verified administrator login. Communicate downtime, client reauthorization and the need to replace podcast subscription URLs and reconnect cast clients.
2. **Freeze writes.** Stop application writers and identity changes. Capture a final consistent recovery point for PostgreSQL, OpenBao, configuration and keys. Retain the exact old images and private inputs. Apply the final identity delta and reconcile all group memberships against the reviewed inventory.
3. **Switch once.** Stop the Authentik server and worker. Deploy the Rauthy configuration with one trusted issuer. Invalidate only the `FROSTSTREAM_AUTH_SESSIONS` NATS ticket bucket. Version Full cast and podcast token purposes and reissue links because they embed subject and group snapshots. Preserve unrelated NATS data and Data Protection keys.
4. **Verify before reopening.** Check admin recovery, member denial, a known user's private data, directory grants, refresh and logout. Monitor authentication failures, unexpected denials, sync errors and duplicate subjects. Keep normal traffic closed on any ownership mismatch, privilege escalation or admin lockout.
5. **Rollback if needed.** Stop new writers, restore the prior release, issuer routes, settings and matched pre-cutover state, clear stale browser tickets and repeat the ownership and authorization checks. After writes resume, capture and reconcile the delta before restoring an older snapshot. Never silently discard new data.
6. **Retire after acceptance.** Once a new backup has passed a restore drill and the rollback window has closed, revoke old credentials and decommission retained Authentik resources under the installation's retention policy. Keep instructions for restoring old backups with the old release. Update `README.md`, `src/AppHost/Full/Security/README.md`, the [installation and recovery guide](src/docs/implementation-history/installation-recovery.md) and current validation notes. Preserve historical evidence.

**Done when** a clean Full install, a converted installation and a restored installation all pass with Authentik offline, Lite passes independently, and a repository search for `authentik`, `akadmin`, `/application/o/` and `/api/v3/core/` finds only documented compatibility names, migration material, negative tests or historical records.
