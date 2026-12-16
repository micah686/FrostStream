#!/usr/bin/env python3
"""Check generated source paths without starting services (PyYAML 6.0.3)."""
import argparse
from pathlib import Path
import re
import sys

import yaml

ROOT = Path(__file__).resolve().parents[2]


def check(edition, package):
    spec = yaml.safe_load((package / "docker-compose.yaml").read_text())
    variables = dict(line.split("=", 1) for line in (package / ".env").read_text().splitlines()
                     if "=" in line and not line.startswith("#"))
    writable = {
        "/data": "LITE_BINDMOUNT_0",
        "/backups": "FROSTSTREAM_BACKUP_ROOT",
        "/bootstrap": "FROSTSTREAM_OPENBAO_BOOTSTRAP_ROOT",
        "/backup-sources/openbao-keys": "FROSTSTREAM_OPENBAO_BOOTSTRAP_ROOT",
    }
    for name, service in spec["services"].items():
        if build := service.get("build"):
            context = (package / build["context"]).resolve()
            expected = ROOT.parent if build["dockerfile"].startswith("src/") else ROOT
            if context != expected:
                sys.exit(f"{edition}/{name}: unexpected build context {context}")
            dockerfile = (context / build["dockerfile"]).resolve()
            if not dockerfile.is_relative_to(context) or not dockerfile.is_file():
                sys.exit(f"{edition}/{name}: missing or external Dockerfile {dockerfile}")
        for mount in service.get("volumes", []):
            if mount.get("type") != "bind":
                continue
            source = mount["source"]
            match = re.fullmatch(r"\$\{(\w+)(?::-(.+))?\}", source)
            if match:
                key, fallback = match.groups()
                value = variables.get(key, "").strip("'\"") or fallback
                if not value or writable.get(mount["target"]) != key:
                    sys.exit(f"{edition}/{name}: unexpected or unresolved bind {key}")
                path = (package / value).resolve()
                if not path.is_relative_to(package) and not path.is_relative_to(ROOT / ".artifacts"):
                    sys.exit(f"{edition}/{name}: external writable bind {path}")
            else:
                path = (package / source).resolve()
                if not path.is_relative_to(ROOT) or not path.exists():
                    sys.exit(f"{edition}/{name}: missing or external bind input {path}")
    print(f'PASS: {edition}, {len(spec["services"])} services, portable source/build paths.')


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("edition", nargs="*")
    cli.add_argument("--package", type=Path)
    args = cli.parse_args()
    if args.package and len(args.edition) != 1:
        cli.error("Specify one edition with --package")
    for edition in args.edition or ["Lite", "Full"]:
        if edition not in ("Lite", "Full"):
            cli.error("Expected Lite or Full")
        check(edition, (args.package or ROOT / edition / "docker-compose").resolve())
