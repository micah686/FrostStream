# Cut over an existing Full installation

Use this procedure for a supported, checksummed Full baseline with stable user UUIDs. Fresh installations use [deployment](DEPLOYMENT.md). Lite has no provider change. Run Python commands from the new checkout root. Use absolute paths outside the checkout for all private artifacts. Keep shell tracing, HTTP traces, Compose configuration dumps and browser recording off. Record decisions, counts and hashes in the change record. Keep actual inventories, secrets and backup keys in separate protected storage.

## Rehearse and notify

Assign an operator, an independent administrator and a rollback decision maker. Agree on a maintenance window, recovery point, rollback deadline, retention policy and escalation channel. Record the exact old release, image digests including locally built images, Compose project and overrides, private settings, verified routes and issuer, store and model IDs, volumes, bind paths, keys and recovery procedure. Save restorable images and configuration before building replacement tags.

Restore a matched copy **with that release** into an isolated environment with separate volumes, routes and no delivery of external jobs or mail. Check two known owners, their GUIDs, private records, secret access, an ordinary member, disabled accounts, existing grants and an administrator. Rehearse every step below, including rollback. Keep the same intended public issuer in isolation using private DNS. Prove that an independent administrator can recover access to both Rauthy and FrostStream. Reserve a separate provider administrator and verify recovery addresses through a trusted channel. Arrange password setup, MFA and passkey re-enrollment and recovery codes. The import provides no previous password, second factor or mail service.

A disposable development check can use a trusted prior build. Supply its absolute DLL path with its original runtime files alongside it. It initializes and reopens a restored PostgreSQL copy using the old executable. Its previous directory is synthetic. The packaged tests exercise real browser sessions in separate disposable projects.

```sh
dotnet build FrostStream.slnx -m:1
python3 src/tooling/rauthy/check_import.py --previous-databridge "$previous_dll"
python3 src/tooling/recovery/check-rauthy-recovery.py
python3 src/tooling/recovery/check-rauthy-recovery.py --converted
```

Send the approved notice through the installation's established channel. Suggested text follows.

> FrostStream will be unavailable during [window and time zone]. After service returns, open [known site] to set your password through [verified recovery process]. Re-enroll MFA and passkeys, store your recovery codes and sign in again on each device. Reauthorize connected clients, replace saved podcast subscriptions with newly generated feed URLs and disconnect and reconnect cast receivers. If private data is missing or access looks wrong, stop using the account and contact [support]. Never send passwords, feed links, cookies or recovery codes to support.

## Freeze and prepare the final copy

1. Close public traffic. Drain work, stop application writers including workers, scheduler, media processor, WebAPI and DataBridge, and suspend imports, external identity sync, enrollment and administrative changes. Freeze OpenFGA and secret changes. Keep the old directory readable only by the inventory operator. Record outstanding work. Verify the freeze independently.
2. Capture and deep-verify a final PostgreSQL backup with WAL and the matching OpenBao Raft snapshot and checksums under one label. Escrow the unseal material, configuration, complete Data Protection ring, certificates and private inputs separately. Protect media, sidecars, optional chat and unrelated JetStream state separately. Restore this point into a **new isolated target**. Retain the untouched old volumes and recovery point. Never share writable database volumes or backup repositories between running clusters.
3. Prepare the [new Full graph](DEPLOYMENT.md) privately in a separate directory. The package generator creates **fresh** credentials. Merge and validate the installation's existing non-identity settings in the private Compose file and the effective Compose configuration, including project and storage paths, PostgreSQL and NATS credentials, OpenBao token and bootstrap, Typesense, backup/API tokens, media storage and optional chat. Pin the existing OpenFGA store, model and owner subjects. Disable auto-provisioning during verification with `OpenFga__AutoProvision=false` on WebAPI when using an already seeded catalog. Never point a rehearsal at the live store. Keep the new Rauthy secrets and exact new issuer. Remove old provider inputs from the new environment. Select an enabled imported member of `admins` as the operator, distinct from the provider administrator.
4. Verify the target's recovered application and authorization databases before starting initialization. Run the target's `postgres-init` against the restored cluster to create a dedicated empty `rauthydb` and restricted login. With application services still stopped, run `docker compose run --rm --no-deps databridge --Persistence:InitializeOnly=true` in the target project. Check the [import prerequisites and private environment](IMPORT.md#prepare-a-frozen-copy). Point PostgreSQL and OpenFGA at the frozen **target**, and the legacy API at the frozen source. For internal services use an isolated authenticated tunnel to loopback or verified HTTPS. Do not publish internal ports publicly.

## Review the delta and bind

Use the rehearsal inventory and its recorded SHA-256 to retain proposed external IDs by UUID. Take a complete fresh inventory, including late writes. Review the diff privately, including added, removed and disabled accounts, orphaned owners, changed memberships, policy principals, grants, ownership counts and GUIDs. Each new UUID gets a distinct ID. Any discrepancy or unresolvable principal blocks the switch. Never edit an already approved file to work around a conflict.

```sh
umask 077
tool=src/tooling/rauthy/import_identities.py
switch=src/tooling/rauthy/cutover.py
python3 "$tool" "$final" inventory --previous "$rehearsal" --reviewed "$rehearsal_digest"
# After independent review set digest to the newly approved SHA-256.
python3 "$tool" "$final" stage --reviewed "$digest"
```

Set `review="$final"` and follow [isolated import](DEPLOYMENT.md#isolated-import) before first provider startup. Use the staged files in place of the fresh operator. Do not start the full graph yet. Keep both application routes closed. The import requires the legacy directory through the last apply check.

```sh
python3 "$tool" "$final" verify
python3 "$tool" "$final" apply --reviewed "$digest"
```

Recheck the freeze. If inputs drift, start again on a fresh frozen copy and empty provider. Do not reuse a partially provisioned directory for a different review.

## Switch once and reconcile

Stop the legacy server and worker in their original project. Keep the stopped resources for rollback. Remove their routes and credentials from active services. No legacy directory is contacted by the remaining checks. Provide the same target settings plus `RAUTHY_ADMIN_EMAIL` for the separate provider administrator, `RAUTHY_API_KEY` with Users and Groups read, and the active `OPENFGA_AUTHORIZATION_MODEL_ID`. Reconciliation needs tuple write access.

```sh
docker compose -p "$old_project" -f "$old/docker-compose.yaml" stop authentik authentik-worker
unset AUTHENTIK_URL AUTHENTIK_API_TOKEN
python3 "$switch" "$final" plan --reviewed "$digest"
python3 "$switch" "$final" reconcile --reviewed "$digest"
python3 "$switch" "$final" verify --reviewed "$digest"
```

The plan prints counts only. It checks the frozen digest, exact bindings, directory including disabled users, local owners, policies and non-membership tuples. It removes stale memberships globally before adding missing memberships. A retry re-reads the store and only applies outstanding changes. Stop on unreviewed changes, partial enumeration or a failed verification. Keep application access closed and allocation disabled.

Use the new WebAPI image against the **existing installation's actual NATS** while all ticket writers are stopped. Confirm the connection, account and project first. Keep the existing NATS container and its storage intact. Some installations have no persistent JetStream mount. A new empty server does not invalidate tickets on a retained server. If moving servers, preserve unrelated streams and invalidate the ticket bucket on each retained copy before use. Do not run `down -v`, remove orphans, replace JetStream or rotate the Data Protection ring.

```sh
docker compose -p "$project" -f "$target/docker-compose.yaml" run --rm --no-deps -T webapi \
  --invalidate-auth-sessions FROSTSTREAM_AUTH_SESSIONS
```

The command fails on a missing or unexpected bucket and checks that no messages remain. Investigate a failure before continuing. Run the startup verification jobs and start only the services needed for canary access. Preserve the matching NATS endpoint and prevent Compose from recreating existing stateful dependencies. Route private canaries to one issuer and one application origin. Do not configure fallback trust. Keep all other writers stopped.

## Verify and reopen

- Check provider recovery, password setup, MFA, passkey enrollment and independent administrator login. Check `/readyz`, OpenFGA initialization and `/api/auth/me`. Compare the stable administrator UUID to the review. Verify access to the access-control catalog and directory results and inspect the expected direct and group grants. An ordinary member must receive 403 for the catalog. Disabled and unbound accounts must fail.
- Verify two owners' existing private playlists in both directions, notes, preferences, watch state and a private secret through normal application behavior. Check for missing or duplicate users and unexpected GUIDs. Avoid writes to the reviewed records. Test refresh, CSRF-protected logout, replay denial and rejection of old issuer, cast and podcast credentials.
- Check authentication failures, unexpected 401/403 responses, directory or OpenFGA sync errors, duplicate subjects, issuer mismatches and admin lockout. Keep traffic closed on any mismatch. Preserve diagnostic counts without identifiers or tokens. Repeat the frozen verification after the canaries.

```sh
python3 "$switch" "$final" verify --reviewed "$digest"
# Only after independent sign-off, supply the tested administrator's stable FrostStream UUID.
python3 "$switch" "$final" accept --reviewed "$digest" --verified-admin "$admin_subject"
```

Acceptance checks the effective all-endpoints grant and enables new identity allocation once, under a database lock. It cannot prove human sign-in or recovery. Record those observations separately. Start remaining writers and reopen gradually. Monitor the same indicators through the rollback window. Reauthorize clients. Users must generate new podcast feed links and reconnect cast devices while signed in. These scoped credentials carry authorization snapshots and cannot be migrated in bulk. Never log or distribute replacement links centrally.

## Roll back or retire

**Before rollback**, close traffic, stop all new writers and provider changes, preserve the failed state and clear the ticket bucket again using the new image. If any new writes occurred, including enrollment, capture a second matched recovery set. Reconcile the delta with the owners of each affected store before reverting. If reconciliation is unsafe, stay closed and recover forward. Do not silently discard changes.

Restore the exact prior images, Compose files, private inputs, key rings, database cluster including the previous directory, matching OpenBao snapshot, media and routes. Use that release's restore instructions and credentials for every pre-switch backup. Bring up only the prior issuer, then check administrator recovery, private ownership, member denial, grants, client reauthorization and logout before reopening. Account for still-valid historical media credentials on the prior release.

**Retirement requires separate approval** after acceptance, a successful [new backup restore drill](../recovery/RAUTHY_RECOVERY.md) and expiry of the rollback window. Record the new backup label and restore result. Revoke old directory/API tokens, OIDC client credentials and migration access. Remove obsolete routes, jobs, secrets, server and worker containers and provider-only files under the installation's retention policy. Inspect dependencies and ownership first. Do not remove shared PostgreSQL roles, volumes, NATS, keys or OpenFGA. A retained `authentikdb` remains in cluster-wide physical backups until the database is separately retired. Review its retention and access with the database owner. Preserve encrypted historical recovery sets, images, private inputs and old-release restore instructions for as long as those backups must remain recoverable. Verify the new graph with the legacy provider offline and repeat the backup drill after retirement.
