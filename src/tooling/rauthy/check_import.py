"""Disposable phase 2 rehearsal. Build the solution in Debug before running."""
from contextlib import ExitStack
import json
import os
from pathlib import Path
import secrets
import subprocess
import sys
from tempfile import TemporaryDirectory
from unittest.mock import patch
from uuid import uuid4

from fixture import POSTGRES, Provider, _docker, _wait, free_port, rauthy
import import_identities as migration

SRC = Path(__file__).resolve().parents[2]
OWNERS = [str(uuid4()) for _ in range(4)]


def check(phase):
    subprocess.run(["dotnet", SRC / "Tests/UnitTests/bin/Debug/net11.0/UnitTests.dll",
                    "--treenode-filter", "/*/*/IdentityImportTests/*"],
                   env=dict(os.environ, FS_IMPORT_TEST_PHASE=phase), check=True)


def seed():
    # Recreate the previous release's supported baseline with no mapping tables.
    migration.sql("DROP TABLE auth.external_identities, auth.identity_allocation; TRUNCATE auth.froststream_users;")
    for i, sub in enumerate(OWNERS[:2]):
        migration.sql(f"""
            INSERT INTO auth.froststream_users(id,authentik_subject_id,display_name,preferences)
              VALUES (gen_random_uuid(),'{sub}','same','{{"notifications":{{"enabled":{str(i == 0).lower()}}}}}');
            INSERT INTO playlists.user_playlists(playlist_id,owner_subject,name) VALUES ('{sub}','{sub}','mine');
            INSERT INTO notes.user_notes(owner_subject,target_type,target_id,note)
              VALUES ('{sub}','video','{sub.replace("-", "")}','mine');
            INSERT INTO downloads.download_config_sets(owner_subject,key,name) VALUES ('{sub}','{sub}','mine');
            INSERT INTO auth.cookie_profiles(id,owner_subject,profile_key) VALUES (gen_random_uuid(),'{sub}','{sub}');
            INSERT INTO media.media(media_guid) VALUES ('{sub}');
            INSERT INTO media.watch_states(owner_subject,media_guid,completed,last_played_at)
              VALUES ('{sub}','{sub}',false,now());
            INSERT INTO media.user_media_likes VALUES ('{sub}','{sub}',now(),now());
        """)
    migration.sql(f"""
        INSERT INTO auth.access_policies(policy_id,name) VALUES ('{OWNERS[0]}','test');
        INSERT INTO auth.access_policy_assignments VALUES ('{OWNERS[0]}','user','{OWNERS[1]}');
    """)


def fga_setup(url):
    store = migration.api(url + "/stores", None, {"name": "rehearsal"})["id"]
    base = url + "/stores/" + store
    model = json.loads((SRC / "AppHost/Full/Security/Auth/OpenFgaModel.json").read_text())
    migration.api(base + "/authorization-models", None, model)
    keys = [dict(user="user:" + sub, relation="grantee", object="capability_group:" + sub)
            for sub in OWNERS[:3]]
    migration.api(base + "/write", None, {"writes": {"tuple_keys": keys}})
    os.environ.update(OPENFGA_ENDPOINT=url, OPENFGA_STORE_ID=store, OPENFGA_BOOTSTRAP_OWNER_SUB=OWNERS[0])
    os.environ.pop("OPENFGA_API_TOKEN", None)
    return base


def grants(base, subjects):
    for i, sub in enumerate(subjects):
        for j, target in enumerate(OWNERS[:3]):
            key = dict(user="user:" + sub, relation="grantee", object="capability_group:" + target)
            result = migration.api(base + "/check", None, {"tuple_key": key})
            migration.require(result["allowed"] == (i == j), "Direct grant changed")


def synthetic_directory(url, authorization, body=None):
    if not url.startswith("https://authentik.invalid/"):
        return real_api(url, authorization, body)
    if "/groups/" in url:
        return dict(results=[dict(name="admins")], pagination=dict(count=1, next=0))
    first = url.endswith("&page=1")
    users = []
    for i in (range(2) if first else range(2, 4)):
        groups = ["admins"] if i < 2 else []
        users.append(dict(uuid=OWNERS[i], type="internal", username=f"user{i}", is_active=i != 3,
                          email=f"user{i}@example.test", groups=groups, groups_obj=[dict(name=g) for g in groups]))
    return dict(results=users, pagination=dict(count=4, next=2 if first else 0))


real_api = migration.api


def must_reject(operation):
    try:
        operation()
    except ValueError:
        return
    raise AssertionError("Unsafe inventory or operation was accepted")


def main():
    with ExitStack() as stack:
        folder = Path(stack.enter_context(TemporaryDirectory())) / "review"

        def service(image, port, *args, options=()):
            container = _docker("run", "-d", "-p", f"127.0.0.1::{port}", *options, image, *args)
            stack.callback(_docker, "rm", "-fv", container)
            return container, _docker("port", container, f"{port}/tcp")

        password = secrets.token_hex(24)
        db, address = service(POSTGRES, 5432, options=("--tmpfs", "/var/lib/postgresql", "-e",
                              "POSTGRES_DB=froststreamdb", "-e", "POSTGRES_PASSWORD=" + password))
        bao_token = secrets.token_hex(24)
        bao, vault = service("openbao/openbao:2.5.5", 8200, "server", "-dev",
                             "-dev-listen-address=0.0.0.0:8200", "-dev-root-token-id=" + bao_token)
        fga, url = service("openfga/openfga:v1.18.0", 8080, "run")
        _wait(db, lambda: subprocess.run(["docker", "exec", db, "pg_isready", "-q", "-h", "127.0.0.1",
                                          "-U", "postgres", "-d", "froststreamdb"]).returncode == 0)
        _wait(fga, lambda: real_api("http://" + url + "/healthz", None))
        _wait(bao, lambda: real_api("http://" + vault + "/v1/sys/health", None))
        provider = Provider(free_port())
        os.environ.update(PG_CONTAINER=db, PGUSER="postgres", RAUTHY_AUTHORITY=provider.issuer,
                          FS_IMPORT_TEST_DB=f"Host=127.0.0.1;Port={address.split(':')[1]};Database=froststreamdb;"
                                            f"Username=postgres;Password={password}",
                          FS_IMPORT_TEST_OWNERS=",".join(OWNERS), FS_IMPORT_TEST_IDS="",
                          FS_IMPORT_TEST_BAO="http://" + vault, FS_IMPORT_TEST_TOKEN=bao_token,
                          AUTHENTIK_URL="https://authentik.invalid", AUTHENTIK_API_TOKEN="test")
        check("fresh")
        migration.sql("UPDATE public.froststream_installation_baseline SET checksum='changed';")
        must_reject(migration.database)
        checksum = migration.BASELINE["sqlSha256"]
        migration.sql(f"UPDATE public.froststream_installation_baseline SET checksum='{checksum}';")
        seed()
        base = fga_setup("http://" + url)
        grants(base, OWNERS[:3])
        check("before")
        stack.enter_context(patch.object(migration, "api", synthetic_directory))

        def run(*args):
            with patch.object(sys, "argv", ["import_identities.py", str(folder), *args]):
                migration.main()

        run()
        review = json.loads((folder / "review.json").read_text())
        approval = ["--reviewed", migration.digest(review)]
        require = migration.require
        db_state = migration.database()
        require(not db_state["bindings"] and not db_state["allocation"], "Old baseline must default to frozen")
        source = review["source"]
        duplicate = dict.fromkeys(OWNERS, "A" * 24)
        require(migration.plan(source, [], duplicate)["errors"], "Duplicate approved")
        missing = dict(source, owners=[str(uuid4())])
        require(migration.plan(missing, [], {})["errors"], "Unresolved owner approved")
        orphan = str(uuid4())
        private = dict(source, local={orphan: str(uuid4())})
        require(orphan in migration.plan(private, [], {})["orphaned"], "Orphan omitted")
        must_reject(lambda: run("stage", "--reviewed", "unreviewed"))
        must_reject(lambda: migration.bind(review))
        run("stage", *approval)
        conflicting = dict(review["mapping"][0], subject_id=orphan)
        require(migration.plan(source, [conflicting], {})["errors"], "Conflicting binding approved")
        # A conflict even after preflight must roll back the entire transaction.
        migration.sql(f"INSERT INTO auth.external_identities VALUES ('test','other','{OWNERS[0]}',true);")
        must_reject(lambda: migration.bind(review))
        require(len(migration.database()["bindings"]) == 1, "Partial import")
        migration.sql("TRUNCATE auth.external_identities;")
        with rauthy("http://localhost:5000", provider=provider, import_folder=folder / "bootstrap"):
            os.environ["RAUTHY_API_KEY"] = "probe$" + provider._key
            run("verify")
            run("apply", *approval)
            run("apply", *approval)
            by_subject = {r["subject_id"]: r["external_sub"] for r in review["mapping"]}
            os.environ["FS_IMPORT_TEST_IDS"] = ",".join(by_subject[sub] for sub in OWNERS)
            check("after")
            after = migration.database()
            require(after["local"] == source["local"], "Sign-in changed a local GUID or created a duplicate")
            bindings = after["bindings"]
            resolved = {r["external_sub"]: r["subject_id"] for r in bindings if r["enabled"]}
            grants(base, [resolved[by_subject[sub]] for sub in OWNERS[:3]])
            print("PASS import replay, owner isolation, secrets, disabled account and pre-login grants")


if __name__ == "__main__":
    main()
