# Preserve Full subjects during a Rauthy conversion

Run this separately from the installer. Fresh Full databases automatically allocate UUIDs. On an existing supported baseline the new tables start with allocation **off**. Restarting DataBridge preserves the setting. Lite has no identity map.

The [new Full deployment](DEPLOYMENT.md) starts Rauthy and bootstraps a fresh operator by default. This procedure prepares the map on an isolated copy with reviewed users. Use the [cutover runbook](CUTOVER.md) to rehearse, freeze the source, approve the final delta, verify ownership and decide on rollback.

## Rehearse with synthetic accounts

From the repository root with Docker, .NET 11 and Python 3.10+ run

```sh
dotnet build FrostStream.slnx -m:1
python3 src/tooling/recovery/verify-baselines.py
python3 src/tooling/rauthy/check_import.py
```

The rehearsal uses disposable PostgreSQL, OpenFGA, OpenBao and Rauthy 0.38.3. It simulates paginated Authentik responses and routes requests through an in-process test bus to the actual consumers. It checks concurrent creation, case sensitivity, invalid mappings, failed transactions, pre-login grants, disabled users, replay and two-way ownership before and after conversion. The two administrators use the same secret keys under different user paths. It exercises the resolver with controlled claims. Use `--previous-databridge /absolute/path/to/FrostStream.Full.DataBridge.dll` to exercise a restored database and rollback with a trusted previous release. The [converted package check](../recovery/RAUTHY_RECOVERY.md) exercises browser login and restore separately.

## Prepare a frozen copy

1. Restore a matched backup into isolation. Keep the old issuer, directory and OpenFGA readable. Stop application writers and freeze changes to accounts, memberships, grants and owners throughout. The script cannot lock external services. Retain the original restore point.
2. Run the Full DataBridge schema initializer against the **copy** with `Deployment__Mode=Full`, `Persistence__InitializeOnly=true` and `ConnectionStrings__froststreamdb` set to the restored database. The initializer adds the tables transactionally. Both it and the import reject unknown baseline metadata. Do not initialize an empty database as a substitute for the restored one.
3. Prepare an empty isolated Rauthy database, a separate Rauthy administrator and a short-lived API key with Users and Groups read permission. Keep signup, external mail delivery and public access off. Reserve the canonical issuer with its trailing slash. Use HTTPS except on loopback.

Supply private settings through the environment. Keep credentials and the entire review directory outside the checkout, logs and package output.

| Input | Value |
| --- | --- |
| PostgreSQL | Use local `psql` with libpq settings and a private password file, or set `PG_CONTAINER` and `PGUSER` for container-local `psql` with existing local authentication. The database is always `froststreamdb`. The operator needs read access to source tables, temporary tables, and write and lock access to the two new identity tables. |
| `AUTHENTIK_URL`, `AUTHENTIK_API_TOKEN` | Server root and a token able to enumerate all users and groups. |
| `OPENFGA_ENDPOINT`, `OPENFGA_STORE_ID`, optional `OPENFGA_API_TOKEN` | Server root, exact FrostStream store ID and read credential if required. |
| `OPENFGA_BOOTSTRAP_OWNER_SUB` | Exact comma-separated configured owner subjects. Explicitly set an empty string when there are none. |
| `RAUTHY_AUTHORITY`, `RAUTHY_API_KEY` | Exact issuer ending in `/auth/v1/` and the complete API key including its name and literal dollar sign. Verification, apply and offline cutover checks need the key. |

## Review, provision and bind

Choose a new private directory under an existing private parent. Set the rehearsal and final folder variables in the [cutover procedure](CUTOVER.md#review-the-delta-and-bind) to different absolute paths. The default action only reads the services and writes a local inventory.

```sh
tool=src/tooling/rauthy/import_identities.py
review="$HOME/froststream-conversion"
python3 "$tool" "$review"
```

For a final inventory, run `python3 "$tool" "$final" inventory --previous "$review" --reviewed "$approved"` on the newly restored frozen copy. This carries over proposed IDs by exact UUID under the same issuer and store. It requires a new private folder. Compare both inventories and use the final folder and its independently approved digest for all subsequent steps.

Inspect `review.json`. Cross-check UUIDs against the old directory, local GUIDs, ownership counts, enabled state, groups, grants, policy assignments and configured owners. Check users with grants but no local row. Confirm an enabled FrostStream administrator. Review every proposed UUID to Rauthy ID pair. The printed digest covers the review file.

- Each internal or external account receives its own random 24-character Rauthy ID. Names and email supply profile data only. Verify ownership of each recovery address independently. Missing or duplicate addresses and unsupported groups require correction before staging.
- `noninteractive` lists service accounts excluded from provisioning. Any unresolved user grant, membership, policy principal or configured owner blocks conversion. Resolve it in the source and repeat the dry run in a new directory.
- `orphaned` lists subjects with local rows or private records but no interactive directory account. Investigate every entry and document its disposition. Their data and secrets remain at the original keys with no new binding. Never assign them to a similarly named account.

After approval, supply the exact reviewed digest and stage once.

```sh
approved='REPLACE_WITH_REVIEWED_SHA256'
python3 "$tool" "$review" stage --reviewed "$approved"
```

Staging freezes allocation, records the approved digest and creates private `bootstrap/users.json` and `bootstrap/groups.json`. Provide both to the isolated Rauthy container in its configured bootstrap directory before its first start. The standalone fixture uses `/app/bootstrap/`. For the Full Compose graph, follow the [isolated import instructions](DEPLOYMENT.md#isolated-import). Give only the service account read access to the copies. Keep its administrator separate. Start the isolated provider. The generated passwords are random and emails start unverified. Arrange secure account recovery and MFA re-enrollment separately. Disabled accounts remain disabled in both the provider and forward lookup.

```sh
python3 "$tool" "$review" verify
python3 "$tool" "$review" apply --reviewed "$approved"
```

Verify checks discovery and each live directory record by exact ID. Apply repeats verification, checks the staged digest and commits only an exact one-to-one map. It re-reads the inventory after commit. Repeating apply against unchanged inputs preserves bindings and grants. It never writes local users, private records, OpenBao or OpenFGA. Remove the bootstrap password files from the service after successful provisioning and protect the audit record.

**Keep allocation off through acceptance.** If verification fails, source data changes or a post-commit comparison fails, keep traffic closed. Investigate the discrepancy and restart from the matched restore point and an empty target provider for a new review. Do not clear the gate to bypass a failure. Use [offline reconciliation and acceptance](CUTOVER.md#switch-once-and-reconcile) to verify the live target and release the allocation gate once. Do not enable allocation by hand.
