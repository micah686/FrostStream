#!/usr/bin/env python3
"""Exercise generated Full auth and paired recovery in two disposable Compose projects."""
from contextlib import ExitStack
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import subprocess as sp
import tempfile
import time
from urllib.request import Request, urlopen
from uuid import uuid4

import yaml

INSTALL = Path(__file__).resolve().parents[1] / "installation"
RUN = ("run", "--rm", "--no-deps", "-T")
BUILDS = ("frontend", "webapi", "backupservice", "databridge", "postgres")


def port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def settings(path):
    return dict((k, v.strip("'\"")) for k, v in (line.split("=", 1) for line in
                path.read_text().splitlines() if "=" in line and not line.startswith("#")))


def prepare(folder, project, origin_port, auth_port):
    sp.run(["python3", INSTALL / "package.py", "Full", folder, "--frontend-port", str(origin_port),
            "--rauthy-port", str(auth_port)], check=True)
    sp.run(["python3", INSTALL / "check-package.py", "Full", folder], check=True)
    sp.run(["python3", INSTALL / "check-compose.py", "Full", "--package", folder], check=True)
    path = folder / "docker-compose.yaml"
    spec = yaml.safe_load(path.read_text())
    services = spec["services"]
    # Never use installation bind mounts or fixed ports. Keep production dependencies.
    for name, service in services.items():
        if name not in ("rauthy", "frontend"):
            service.pop("ports", None)
        if service.get("build"):
            service["image"] = f"localhost/{project}-{name}:test"
            service["pull_policy"] = "never"
        for mount in service.get("volumes", []):
            target = mount["target"]
            if target in ("/backups", "/bootstrap", "/backup-sources/openbao-keys"):
                volume = "repository" if target == "/backups" else "bao-keys"
                spec["volumes"][volume] = {}
                mount.update(type="volume", source=volume)
                mount.pop("bind", None)
            elif target == "/setup.py":
                # Shorten only the test client's lifetime for a real refresh after restart.
                source = Path(mount["source"]).read_text()
                (folder / "setup.py").write_text(source.replace("access_token_lifetime=300", "access_token_lifetime=75"))
                mount["source"] = "./setup.py"
            elif mount["type"] == "bind":
                assert mount.get("read_only"), target
    path.write_text(yaml.safe_dump(spec))


class Stack:
    def __init__(self, folder, project):
        self.folder = folder
        self.project = project

    def compose(self, *args, **kwargs):
        # Do not allow inherited Compose settings to override private fixture values.
        private = settings(self.folder / ".env")
        env = {k: v for k, v in os.environ.items() if k not in private
               and not k.startswith("COMPOSE_")}
        return sp.run(["docker", "compose", "-p", self.project, "-f", "docker-compose.yaml", *args],
                      cwd=self.folder, env=env, check=True, **kwargs)

    def cleanup(self):
        if (self.folder / "docker-compose.yaml").exists():
            self.compose("down", "-v", "--timeout", "4")

    def remove_builds(self):
        # Only explicitly tagged images built for this random project. Never
        # remove the pulled dependencies or other installations' images.
        tags = [f"localhost/{self.project}-{name}:test" for name in BUILDS]
        sp.run(["docker", "image", "rm", *tags], stdout=sp.DEVNULL, check=False)

    def read(self, *args):
        return self.compose(*args, stdout=sp.PIPE).stdout.decode().strip()

    def boot(self, origin):
        self.compose("up", "-d", "--no-build", "frontend")
        for _ in range(120):
            try:
                with urlopen(origin + "/readyz", timeout=3) as r:
                    if r.read() == b"Healthy":
                        return
            except OSError:
                pass
            time.sleep(1)
        raise TimeoutError("Full API did not become ready")

    def sql(self, sql, database="froststreamdb"):
        return self.read("exec", "-T", "-u", "postgres", "postgres", "sh", "-ec",
                         'exec psql -X -U "$POSTGRES_USER" -d "$1" -v ON_ERROR_STOP=1 -qAtc "$2"', "sh", database, sql)

    def bao(self, *args):
        return self.read("exec", "-T", "openbao", "sh", "-ec",
                         'export BAO_TOKEN="$OPENBAO_APP_TOKEN"; exec bao "$@"', "sh", "kv", *args)

    def job(self, route, **body):
        def call(path, *args):
            return json.loads(self.read("exec", "-T", "backupservice", "sh", "-ec",
                'exec curl --fail --silent --show-error -H "X-FrostStream-Backup-Token: $Backup__ApiToken" '
                '-H "Content-Type: application/json" "$@"', "sh", "http://localhost:8080/internal/backups/" + path, *args))
        job = call(route, "--data", json.dumps(body))
        for _ in range(240):
            if job["status"] == "completed":
                print("PASS", job["kind"], job.get("resultSummary") or job.get("label"), flush=True)
                return job["label"]
            if job["status"] == "failed":
                raise RuntimeError(job["errorMessage"], job["progress"][-5:])
            time.sleep(1)
            job = call("jobs/" + job["jobId"])
        raise TimeoutError(route)

    def export(self, archive, directory, *paths):
        with archive.open("wb") as output:
            self.compose("exec", "-T", "-u", "0", "backupservice", "tar", "-C", directory, "-cf", "-", *paths, stdout=output)

    def helper(self, script, **kwargs):
        self.compose(*RUN, "--user", "0", "--entrypoint", "sh", "backupservice", "-ec", script, **kwargs)


def provision(stack, users, key):
    stack.compose("build", *BUILDS)
    stack.compose("up", "-d", "rauthy-configure")
    stack.compose("wait", "rauthy-configure")
    # One-time bootstrap only. The application never receives the test management key.
    stack.compose(*RUN, "rauthy-configure", "python", "-c", """
import json, sys, time
from contextlib import ExitStack
from pathlib import Path
users, key = json.load(sys.stdin)
def append(name, item):
    p = Path('/identity/bootstrap', name+'.json')
    p.write_text(json.dumps(json.loads(p.read_text()) + [item]))
for name, user in users.items():
    append('users', dict(email=user['email'], given_name=name.title(), roles=['user'], enabled=True,
           groups=['admins' if name=='bob' else 'users'], email_verified=True, password={'Plain':user['password']}))
append('api_keys', dict(name='probe', secret={'Plain':key}, exp=int(time.time())+1800,
       access=[dict(group='Secrets', access_rights=['update']), dict(group='Users', access_rights=['read','update'])]))
""", input=json.dumps([users, key]).encode())
    stack.compose("up", "-d", "--no-deps", "rauthy")
    stack.compose(*RUN, "rauthy-verify")


def recover(source, target, root, label, origin, browser, state, guid, legacy, provider, bob):
    # Escrow must stay separate from the backup repository. Never re-publish
    # the package here: that would generate different secrets for the same DB.
    escrow = root / "escrow"
    escrow.mkdir()
    for name in ("installation.env", ".env"):
        shutil.copy2(source.folder / name, escrow / name)
    source.export(escrow / "keys.tar", "/backup-sources", "openbao-keys", "dataprotection")
    with (escrow / "verified").open("wb") as output:
        source.compose(*RUN, "--entrypoint", "cat", "rauthy-configure", "/identity/verified", stdout=output)
    assert (escrow / "verified").read_bytes() == b"ok"
    source.export(root / "database.tar", "/backups", "pgbackrest", "openbao")
    source.sql("UPDATE public.recovery_probe SET value='after'")
    source.bao("put", "secret/recovery", "value=after")
    identity = "SELECT id, authentik_subject_id FROM auth.froststream_users ORDER BY id"
    grants = "SELECT store, object_type, object_id, relation, _user FROM tuple ORDER BY 1,2,3,4,5"
    owners = source.sql(identity)
    rights = source.sql(grants, "openfgadb")
    assert guid + "|" + legacy in owners and len(owners.splitlines()) == 3
    assert legacy in rights and "admins" in rights
    source.compose("stop", "--timeout", "5")

    target.folder.mkdir()
    for name in ("installation.env", ".env"):
        shutil.copy2(escrow / name, target.folder / name)
    for name in ("docker-compose.yaml", "setup.py"):
        shutil.copy2(source.folder / name, target.folder / name)
    try:
        target.compose(*RUN, "-e", "ENC_KEYS=", "rauthy-configure", stderr=sp.PIPE)
        raise AssertionError("Restore accepted missing Rauthy keys")
    except sp.CalledProcessError as error:
        if b"Restore the original private installation settings" not in error.stderr:
            raise
    print("PASS missing encryption key fails with recovery instructions", flush=True)
    target.compose(*RUN, "--entrypoint", "sh", "rauthy-configure", "-ec",
                   "cat >/identity/verified; chown 10001:10001 /identity/verified", input=(escrow / "verified").read_bytes())
    target.compose(*RUN, "backup-init")
    with (root / "database.tar").open("rb") as data:
        target.helper("tar -C /backups -xf -; install -d -o postgres -g postgres /var/lib/postgresql/18/docker", stdin=data)
    target.compose(*RUN, "--entrypoint", "pgbackrest", "backupservice", "--stanza=main", "--set=" + label,
                   "--type=immediate", "--target-action=promote", "restore")
    target.compose("up", "-d", "openbao-bootstrap")
    target.compose("wait", "openbao-bootstrap")
    target.compose(*RUN, "--entrypoint", "sh", "backupservice", "-ec", """
        test "$(sha256sum "$1" | cut -d' ' -f1)" = "$(cat "$1.sha256")"
        exec curl -fsS -H "X-Vault-Token: $Backup__OpenBaoToken" --data-binary "@$1" \
            "$Backup__OpenBaoAddress/v1/sys/storage/raft/snapshot-force"
    """, "sh", "/backups/openbao/" + label + ".raft-snapshot")
    with (escrow / "keys.tar").open("rb") as keys:
        target.helper("tar -C /backup-sources -xf -; test -s /backup-sources/openbao-keys/init.env; "
                      "test -n \"$(find /backup-sources/dataprotection -name '*.xml' -print -quit)\"", stdin=keys)
    time.sleep(3)
    target.compose(*RUN, "openbao-bootstrap")
    target.boot(origin)
    assert target.sql("SELECT value FROM public.recovery_probe") == "before"
    assert target.bao("get", "-field=value", "secret/recovery") == "before"
    assert target.sql(grants, "openfgadb") == rights
    browser("restore", state)
    assert target.sql(identity) == owners
    provider("users/" + bob["id"], "PUT", dict(bob, groups=[]))
    browser("demoted", state)
    target.compose("stop", "--timeout", "5")
    source.boot(origin)
    assert source.sql("SELECT value FROM public.recovery_probe") == "after"
    assert source.bao("get", "-field=value", "secret/recovery") == "after"
    browser("rollback", state)
    assert source.sql(identity) == owners
    print("PASS isolated recovery and rollback", flush=True)


def exercise(root):
    project = "fs-recovery-" + secrets.token_hex(6)
    api, auth = port(), port()
    while auth == api:
        auth = port()
    origin = f"http://localhost:{api}"
    folder = root / "full"
    prepare(folder, project, api, auth)
    source = Stack(folder, project)
    target = Stack(root / "restore", project + "-restore")
    private = settings(folder / "installation.env")
    users = {n: dict(email=n + "@example.test", password=secrets.token_hex(24)) for n in ("bob", "member")}
    key = secrets.token_hex(32)
    issuer = f"http://localhost:{auth}/auth/v1/"

    def provider(route, method="GET", body=None):
        request = Request(issuer + route, method=method, headers={
            "Authorization": "API-Key probe$" + key, "Content-Type": "application/json"},
            data=json.dumps(body).encode() if body else None)
        with urlopen(request, timeout=90) as response:
            return json.loads(response.read() or "null")

    def browser(stage, previous=None):
        result = sp.run(["node", INSTALL / "check-rauthy.mjs"], check=True, text=True, stdout=sp.PIPE,
                        input=json.dumps(dict(origin=origin, issuer=issuer, users=users, stage=stage, previous=previous)))
        return json.loads(result.stdout)

    with ExitStack() as cleanup:
        cleanup.callback(source.remove_builds)
        cleanup.callback(source.cleanup)
        cleanup.callback(target.cleanup)
        provision(source, users, key)
        users["alice"] = dict(email=private["RAUTHY_OPERATOR_EMAIL"], password=private["RAUTHY_OPERATOR_PASSWORD"])
        source.boot(origin)
        bob = provider("users/email/bob%40example.test")
        legacy, guid = str(uuid4()), str(uuid4())
        assert bob["id"].isalnum()
        source.sql(f"""INSERT INTO auth.froststream_users(id,authentik_subject_id,display_name,preferences)
                    VALUES ('{guid}', '{legacy}', 'Bob', '{{}}');
                    INSERT INTO auth.external_identities(issuer,external_sub,subject_id,enabled)
                    VALUES ('{issuer}', '{bob["id"]}', '{legacy}', true);""")
        state = browser("seed")
        assert state["bob"]["subject"] == legacy

        def signing_keys():
            return {k["kid"] for k in provider("oidc/certs")["keys"] if k["alg"] == "RS256"}

        before = signing_keys()
        provider("oidc/rotate_jwk", "POST")
        assert signing_keys() - before, "Signing key did not rotate"
        print("PASS signing key rotation", flush=True)
        source.compose("stop", "frontend", "webapi", "rauthy")
        source.boot(origin)
        browser("restart", state)
        source.bao("put", "secret/recovery", "value=before")
        source.sql("CREATE TABLE public.recovery_probe(value text); INSERT INTO public.recovery_probe VALUES ('before')")
        for mode in ("logical", "physical"):
            label = source.job("jobs", name="recovery", type="full", mode=mode, includeOpenBao=True)
            source.job("verify", label=label, deep=True)
        recover(source, target, root, label, origin, browser, state, guid, legacy, provider, bob)


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Recovery verification requires Python assertions")
    os.umask(0o077)
    with tempfile.TemporaryDirectory(prefix="fs-recovery-") as directory:
        exercise(Path(directory))
