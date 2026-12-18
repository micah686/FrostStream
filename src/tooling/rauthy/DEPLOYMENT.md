# Full deployment with Rauthy

Use an isolated environment with synthetic users for rehearsal. The Full AppHost starts Rauthy. The [Full security module](../../AppHost/Full/Security/README.md) verifies membership and maps subjects for browser and bearer requests. Existing installations must follow the [cutover and rollback procedure](CUTOVER.md) before reopening.

The administrator and operator emails and passwords come from [aspire-development.env](../../Shared/Hosting/AppHostCommon/aspire-development.env). Set both passwords there before starting Aspire or generating a package. They apply when Rauthy first initializes. Changing the file later does not reset existing accounts.

## Fresh package

Run from the repository root with the .NET 11 SDK, Aspire CLI, Docker Compose, Python 3.10+ and PyYAML. Use a new private directory outside the checkout. Keep the checkout available for builds and read-only configuration mounts.

```sh
package="$HOME/froststream-full-test"
python3 src/tooling/installation/package.py Full "$package" \
  --admin-email id-admin@example.test --operator-email operator@example.test \
  --frontend-port 25000 --rauthy-port 25100 --groups moderators
python3 src/tooling/installation/check-package.py Full "$package"
python3 src/tooling/installation/check-compose.py Full --package "$package"
cd "$package"
docker compose up -d --build webapi frontend
docker compose ps -a
```

PostgreSQL initialization creates the dedicated `rauthy` role and `rauthydb`. The configuration job writes private files to `froststream-rauthy-config`. The server mounts them read-only. Expect `postgres-init`, `rauthy-configure` and `rauthy-verify` to exit with code 0. The verifier checks health, discovery, signing keys, groups, the confidential client and the initial operator before WebAPI can start. Public registration is disabled.

The default issuer is `http://localhost:25100/auth/v1/`. The frontend uses `http://localhost:25000`. Only loopback development supports HTTP. In Compose, WebAPI connects to `rauthy:8080` while preserving the public issuer and Host header. Direct Aspire runs use the published endpoint. When the development template leaves secrets blank, the AppHost stores generated credentials in a Docker volume named `froststream-rauthy-secrets-<storage-root-hash>`. Keep that volume with the database and Rauthy configuration volume.

## HTTPS rehearsal

Supply all five options together when generating a separate package.

```sh
python3 src/tooling/installation/package.py Full "$HOME/froststream-https-test" \
  --public-origin https://stream.example.test \
  --authority https://identity.example.test/auth/v1/ \
  --trusted-proxies 10.40.0.10/32 \
  --admin-email id-admin@example.test --operator-email operator@example.test
```

Use the actual proxy source CIDRs. Terminate TLS at the proxy, preserve the public Host, replace forwarded headers with the verified client address and scheme, and restrict access to the backend ports. Route the identity host to Rauthy and the application host to the frontend. The verifier and WebAPI must be able to resolve the public issuer and validate its certificate. Keep the issuer's trailing slash. The callback is `/auth/callback` on the frontend origin and the logout return is `/`.

## Credentials and restart

- Keep `.env`, the private configuration volume and database backups protected. Escrow `ENC_KEYS` and `ENC_KEY_ACTIVE` separately. Replacing them with fresh values can make encrypted data unreadable. Avoid logging the output of `docker compose config`, container environments or browser callbacks.
- The provider administrator and the FrostStream operator are distinct. Use their respective first-boot passwords from the `aspire-development.env` and change them in Rauthy. Only the operator starts in `admins`. WebAPI receives the client secret and the read-only directory key. API keys contain a literal dollar sign. Preserve single quoting in the private Compose file.
- Reuse the same project, volumes and credentials. Use `docker compose up -d` to rerun the startup jobs. The verifier removes bootstrap users, API keys and the plaintext administrator password from the configuration volume on first success. The managed group and client definitions remain. Later starts preserve user memberships, passwords and signing keys.
- If setup is interrupted, inspect `docker compose logs rauthy-configure rauthy-verify` and retry with the same inputs. The initial client-update key expires after 15 minutes. If the client audience still needs repair, have the provider administrator set `default_aud` to the configured API audience or issue a short-lived key with only Clients update rights. Set `RAUTHY_PROVISION_API_KEY` privately for the verifier, rerun verification and revoke the temporary key. Never bypass a failed verifier or remove the configuration volume to retry.

## Isolated import

Follow the [import runbook](IMPORT.md) on a restored copy. Preserve the old provider database for rollback. Use a separate empty `rauthydb` and fresh configuration volume. Configure the operator email to match a reviewed, enabled member of `admins` and include additional reviewed groups in `--groups`. Keep the provider administrator separate from imported users. Keep application writers stopped.

After staging, from the isolated project directory with `review` set to the absolute private review path, run only the configuration dependencies. Replace the fresh operator bootstrap with the reviewed files before Rauthy first starts.

```sh
docker compose up -d rauthy-configure
docker compose wait rauthy-configure
docker compose run --rm --no-deps -v "$review/bootstrap:/review:ro" rauthy-configure \
  sh -ec 'test ! -e /identity/verified
          for f in users.json groups.json; do
            test -s "/review/$f"
            cp "/review/$f" "/identity/bootstrap/$f"
            chown 10001:10001 "/identity/bootstrap/$f"
            chmod 600 "/identity/bootstrap/$f"
          done'
docker compose up -d --no-deps rauthy
docker compose run --rm --no-deps rauthy-verify
```

If configuration runs again before verification, repeat the reviewed file copy before restarting Rauthy. Return to the import runbook to verify exact IDs and apply the reviewed map. A successful deployment check alone does not establish ownership.

## Automated checks

From the repository root, run `python3 src/tooling/rauthy/check_deployment.py` with OpenSSL installed. It publishes two temporary packages and runs only the identity graph against disposable PostgreSQL. It tests custom ports, interrupted setup, API key permissions and interpolation, restart after a demotion, and HTTPS with trusted and untrusted certificate checks. Run `python3 src/tooling/rauthy/run.py` separately for the browser contract.

Follow the [Full recovery rehearsal](../recovery/RAUTHY_RECOVERY.md) for the escrow inventory, deep verification, disposable restore and rollback checks.
