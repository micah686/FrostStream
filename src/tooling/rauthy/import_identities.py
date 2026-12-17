"""Offline, dry-run-first Full conversion. See IMPORT.md for the freeze and review procedure."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
from urllib.parse import quote, urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener
from uuid import UUID

BASELINE = json.loads((Path(__file__).resolve().parents[1] /
                       "recovery/schema-baselines.json").read_text())["full"]
OWNED = ("playlists.user_playlists", "notes.user_notes", "media.user_media_likes",
         "media.watch_states", "downloads.download_config_sets", "auth.cookie_profiles")


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, indent=2).encode()).hexdigest()


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def endpoint(name):
    url = os.environ[name]
    parsed = urlsplit(url)
    require(parsed.hostname and not (parsed.username or parsed.query or parsed.fragment)
            and (parsed.scheme == "https" or
                 (parsed.scheme == "http" and parsed.hostname in ("localhost", "127.0.0.1", "::1"))),
            f"Invalid {name}. Use HTTPS or loopback HTTP.")
    return url


def api(url, authorization, body=None):
    headers = {"Content-Type": "application/json"}
    if authorization:
        headers["Authorization"] = authorization
    request = Request(url, headers=headers, data=None if body is None else json.dumps(body).encode())
    with build_opener(NoRedirect).open(request, timeout=30) as response:
        return json.load(response)


def authentik(path):
    base = endpoint("AUTHENTIK_URL").rstrip("/") + "/api/v3/core/" + path
    page = 1
    count = 0
    while True:
        result = api(f"{base}&page_size=100&page={page}", "Bearer " + os.environ["AUTHENTIK_API_TOKEN"])
        count += len(result["results"])
        yield from result["results"]
        pagination = result["pagination"]
        if not pagination["next"]:
            require(count == pagination["count"], "Incomplete Authentik inventory")
            return
        page += 1
        require(page == pagination["next"], "Unexpected Authentik pagination")


def directory():
    users = {}
    for row in authentik("users/?include_groups=true"):
        sub = row["uuid"]
        require(str(UUID(sub)) == sub and sub not in users, "Invalid or duplicate Authentik UUID")
        groups = sorted(g["name"] for g in row["groups_obj"])
        require(len(groups) == len(row["groups"]) == len(set(groups)), "Incomplete or duplicate groups")
        require(type(row["is_active"]) is bool, "Missing account status")
        require(row["type"] in ("internal", "external", "service_account", "internal_service_account"),
                "Unknown Authentik account type")
        users[sub] = dict(enabled=row["is_active"], groups=groups, email=row["email"],
                          type=row["type"], username=row["username"])
    return users


def tuples():
    store = quote(os.environ["OPENFGA_STORE_ID"], safe="")
    url = endpoint("OPENFGA_ENDPOINT").rstrip("/") + f"/stores/{store}/read"
    token = os.getenv("OPENFGA_API_TOKEN")
    body = {"page_size": 100, "consistency": "HIGHER_CONSISTENCY"}
    keys, seen = [], set()
    while True:
        result = api(url, "Bearer " + token if token else None, body)
        keys.extend(row["key"] for row in result["tuples"])
        cursor = result.get("continuation_token")
        if not cursor:
            return sorted(keys, key=digest)
        require(cursor not in seen, "OpenFGA pagination loop")
        seen.add(cursor)
        body["continuation_token"] = cursor


def sql(statement):
    command = ["psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-d", "froststreamdb"]
    if container := os.getenv("PG_CONTAINER"):
        command = ["docker", "exec", "-i", "-u", "postgres", container, *command, "-U", os.environ["PGUSER"]]
    result = subprocess.run(command, text=True, input=statement, capture_output=True)
    require(result.returncode == 0, "Database operation failed. Check permissions, baseline, "
            "schema initialization, allocation gate and conflicting bindings.")
    return result.stdout.strip()


CHECK = f"""
DO $$ BEGIN
 IF (SELECT count(*) FROM public.froststream_installation_baseline) <> 1 OR NOT EXISTS
    (SELECT FROM public.froststream_installation_baseline
     WHERE version={BASELINE['baselineVersion']} AND checksum='{BASELINE['sqlSha256']}')
 THEN RAISE EXCEPTION 'Unsupported baseline'; END IF;
END $$;
"""


def database():
    # No preferences, notes, cookies or credentials leave PostgreSQL.
    owners = " UNION ALL ".join(
        f"SELECT '{table}' AS resource, owner_subject, count(*) AS total FROM {table} GROUP BY owner_subject"
        for table in OWNED)
    return json.loads(sql(CHECK + f"""
        SELECT json_build_object(
          'local', (SELECT coalesce(json_object_agg(authentik_subject_id,id),'{{}}') FROM auth.froststream_users),
          'ownership', (SELECT coalesce(json_agg(o ORDER BY resource,owner_subject),'[]') FROM ({owners}) o),
          'policies', (SELECT coalesce(json_agg(p ORDER BY policy_id,principal_type,principal_id),'[]')
                       FROM auth.access_policy_assignments p),
          'bindings', (SELECT coalesce(json_agg(b ORDER BY subject_id),'[]') FROM auth.external_identities b),
          'review', (SELECT review_sha256 FROM auth.identity_allocation WHERE singleton),
          'allocation', (SELECT allowed FROM auth.identity_allocation WHERE singleton)
        );
    """))


def inventory():
    issuer = endpoint("RAUTHY_AUTHORITY")
    require(issuer.endswith("/auth/v1/") and len(issuer) <= 512, "Expected exact Rauthy issuer")
    db = database()
    db.pop("review")
    bindings, allocation = db.pop("bindings"), db.pop("allocation")
    require(type(allocation) is bool, "Missing allocation gate")
    owners = [v.strip() for v in os.environ["OPENFGA_BOOTSTRAP_OWNER_SUB"].split(",") if v.strip()]
    groups = sorted(g["name"] for g in authentik("groups/?include_users=false"))
    require(len(set(groups)) == len(groups), "Duplicate group names")
    return dict(issuer=issuer, users=directory(), groups=groups, tuples=tuples(), owners=owners,
                store=os.environ["OPENFGA_STORE_ID"], **db), bindings, allocation


def plan(snapshot, bindings, proposed):
    users = snapshot["users"]
    active = set(snapshot["owners"])
    active.update(p["principal_id"] for p in snapshot["policies"] if p["principal_type"] == "user")
    active.update(t["user"][5:] for t in snapshot["tuples"] if t["user"].startswith("user:"))
    private = set(snapshot["local"]) | {o["owner_subject"] for o in snapshot["ownership"]}
    # Authentik-managed robots have no interactive login. Never silently drop a referenced robot.
    people = {sub: u for sub, u in users.items() if u["type"] in ("internal", "external")}
    errors = []
    if not any(u["enabled"] for u in people.values()):
        errors.append("No enabled interactive accounts")
    for sub in sorted(active - people.keys()):
        errors.append(f"Unresolved grant, membership, policy or owner: {sub}")
    groups = {p["principal_id"] for p in snapshot["policies"] if p["principal_type"] == "group"}
    groups.update(t["user"][6:].split("#")[0] for t in snapshot["tuples"] if t["user"].startswith("group:"))
    groups.update(g for u in people.values() for g in u["groups"])
    for group in sorted(groups):
        if group not in snapshot["groups"] or not re.fullmatch(r"[a-zA-Z0-9_/-]{2,64}", group) or group.strip() != group:
            errors.append(f"Unresolved or unsupported group: {group}")
    ids, emails = set(), set()
    rows = []
    existing = {row["subject_id"]: row for row in bindings}
    for sub, user in sorted(people.items()):
        saved = existing.get(sub)
        external = proposed.get(sub) or (saved["external_sub"] if saved else secrets.token_hex(12))
        if not re.fullmatch("[a-zA-Z0-9]{24}", external) or external in ids:
            errors.append(f"Invalid or duplicate target ID for {sub}")
        ids.add(external)
        email = (user["email"] or "").strip().lower()
        if not re.fullmatch(r"[^@\s]+@[^@\s]+", email) or email in emails:
            errors.append(f"Missing, invalid or duplicate provisioning email for {sub}")
        emails.add(email)
        row = dict(issuer=snapshot["issuer"], subject_id=sub, external_sub=external, enabled=user["enabled"])
        if saved and saved != row:
            errors.append(f"Conflicting binding for {sub}")
        rows.append(row)
    if existing.keys() - people.keys():
        errors.append("Unrelated bindings in target map")
    return dict(source=snapshot, mapping=rows, groups=sorted(groups), errors=errors, orphaned=sorted(private - people.keys()),
                noninteractive=sorted(users.keys() - people.keys()))


def bootstrap(review, folder):
    groups = {"admins", "users", "viewers", "owner", *review["groups"]}
    users = []
    for row in review["mapping"]:
        user = review["source"]["users"][row["subject_id"]]
        # 0.38.3 accepts a missing given_name in JSON but PostgreSQL requires it.
        display = user["username"] if re.fullmatch(r"[a-zA-Z0-9 .'-]{1,32}", user["username"]) else "User"
        users.append(dict(given_name=display, id=row["external_sub"], email=user["email"].strip().lower(),
                          roles=["user"], groups=user["groups"] or None, enabled=row["enabled"],
                          email_verified=False, password={"Plain": secrets.token_hex(32)}))
    folder.mkdir(mode=0o700)
    (folder / "users.json").write_text(json.dumps(users))
    (folder / "groups.json").write_text(json.dumps([{"name": g} for g in sorted(groups - {"admin", "user"})]))


def verify(review):
    issuer = review["source"]["issuer"]
    require(api(issuer + ".well-known/openid-configuration", None)["issuer"] == issuer, "Wrong issuer")
    for row in review["mapping"]:
        user = review["source"]["users"][row["subject_id"]]
        found = api(issuer + "users/" + row["external_sub"], "API-Key " + os.environ["RAUTHY_API_KEY"])
        require(found["id"] == row["external_sub"] and found["enabled"] is row["enabled"]
                and found["email"] == user["email"].strip().lower()
                and sorted(found.get("groups") or []) == user["groups"] and found["roles"] == ["user"],
                "Rauthy directory mismatch for " + row["subject_id"])


def freeze(review):
    staged = sql(f"""
        BEGIN;
        {CHECK}
        UPDATE auth.identity_allocation SET allowed=false, review_sha256='{digest(review)}'
        WHERE singleton AND (review_sha256 IS NULL OR (NOT allowed AND review_sha256='{digest(review)}'))
        RETURNING 1;
        COMMIT;
    """)
    require(staged == "1", "Another inventory was staged or this conversion has already been accepted")


def bind(review):
    # Only hex enters the script. Reject any extra, changed or missing binding under the same lock.
    data = json.dumps(review["mapping"]).encode().hex()
    sql(f"""
        BEGIN;
        {CHECK}
        LOCK TABLE auth.external_identities IN SHARE ROW EXCLUSIVE MODE;
        CREATE TEMP TABLE reviewed ON COMMIT DROP AS SELECT * FROM json_populate_recordset(
            NULL::auth.external_identities, convert_from(decode('{data}','hex'),'UTF8')::json);
        INSERT INTO auth.external_identities SELECT * FROM reviewed ON CONFLICT DO NOTHING;
        DO $$ BEGIN
          IF NOT EXISTS (SELECT FROM auth.identity_allocation WHERE singleton AND NOT allowed
                         AND review_sha256='{digest(review)}' FOR UPDATE)
             OR EXISTS (TABLE reviewed EXCEPT ALL TABLE auth.external_identities)
             OR EXISTS (TABLE auth.external_identities EXCEPT ALL TABLE reviewed)
          THEN RAISE EXCEPTION 'Map conflict or allocation enabled'; END IF;
        END $$;
        COMMIT;
    """)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("action", nargs="?", default="inventory",
                        choices=["inventory", "stage", "verify", "apply"])
    parser.add_argument("--previous", type=Path, help="Prior review folder for final inventory on a newly restored copy")
    parser.add_argument("--reviewed", help="SHA-256 printed by the dry run")
    args = parser.parse_args()
    os.umask(0o077)
    path = args.folder / "review.json"
    snapshot, bindings, allocation = inventory()
    if args.action == "inventory":
        proposed = {}
        if args.previous:
            prior = json.loads((args.previous / "review.json").read_text())
            require(digest(prior) == args.reviewed and not prior["errors"], "Prior review digest mismatch")
            require(prior["source"]["issuer"] == snapshot["issuer"] and prior["source"]["store"] == snapshot["store"],
                    "Prior review covers another issuer or store")
            proposed = {r["subject_id"]: r["external_sub"] for r in prior["mapping"]}
        review = plan(snapshot, bindings, proposed)
        args.folder.mkdir(mode=0o700)
        path.write_text(json.dumps(review, indent=2, sort_keys=True))
        print("Review SHA-256", digest(review))
        require(not review["errors"], "Resolve errors in the source and repeat inventory in a new folder")
        return

    review = json.loads(path.read_text())
    proposed = {r["subject_id"]: r["external_sub"] for r in review["mapping"]}
    require(not review["errors"] and review == plan(snapshot, bindings, proposed),
            "Inventory changed, unresolved or conflicting. Repeat dry run.")
    if args.action != "verify":
        require(args.reviewed == digest(review), "Review the inventory and supply its SHA-256")
    if args.action == "stage":
        freeze(review)
        bootstrap(review, args.folder / "bootstrap")
        print("Allocation disabled. Bootstrap the isolated provider and verify.")
        return
    require(not allocation, "Automatic allocation must remain disabled")
    verify(review)
    print("Verified all directory IDs, account states, emails, roles and memberships.", digest(review))
    if args.action == "apply":
        bind(review)
        after, saved, allowed = inventory()
        require(after == snapshot and saved == review["mapping"] and not allowed,
                "Post-import mismatch. Keep traffic closed and investigate.")
        print("Bindings committed. Ownership counts, GUIDs, policy principals and tuples unchanged.")


if __name__ == "__main__":
    main()
