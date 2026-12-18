# Maintainer tooling

Run commands from the repository root. The [project README](../../README.md) lists prerequisites and backend test commands.

## Verify the checkout

After building the solution, run the graph, API, provider, search and schema checks.

```sh
python3 src/tooling/architecture/verify.py --require-restored
python3 src/tooling/recovery/verify-baselines.py
for suite in architecture installation operations; do
  python3 -m unittest discover -s "src/tooling/$suite" || exit 1
done
```

Use `python3 src/tooling/architecture/check-publish-all.py --output <new-directory>` to publish Lite and the five Full module hosts and inspect their settings and dependencies. Review graph changes before using `verify.py --capture`.

## Package and test

```sh
python3 src/tooling/installation/package.py Lite .artifacts/my-lite
python3 src/tooling/installation/check-package.py Lite .artifacts/my-lite
```

The package check validates Compose build paths, mounts and private settings. Add `--base-url http://127.0.0.1:25000` for a running package. Pass `--live-chat` to both commands for a chat-enabled package. For a separate fresh build and startup test, run `python3 src/tooling/installation/verify-install.py Lite` or substitute `Full`. The runner retains volumes. The optional Podman startup helper takes the generated directory via `--package`.

- [Full deployment](../AppHost/Full/Security/DEPLOYMENT.md) covers HTTPS and the provider checks in [RauthyContract](../Tests/RauthyContract/).
- [Full recovery](../AppHost/Full/Security/RECOVERY.md) covers browser access, backup verification and isolated restore.
- [Lite recovery](../docs/implementation-history/installation-recovery.md#repeatable-verification) requires a disposable package. Use `--check-chat-failure` separately on a running disposable Lite package with chat enabled.
- Use `python3 src/tooling/operations/local-runtime.py --help` for SQLite inspection and explicit retries.

[Historical measurements](../docs/verification/current-validation.md) are stored with the verification evidence.
