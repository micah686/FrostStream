"""Validate a frozen Full conversion without contacting the legacy directory. See CUTOVER.md."""
import argparse
import json
import os
from pathlib import Path
from urllib.parse import quote
from urllib.request import Request, build_opener

import import_identities as migration
from import_identities import digest, require


def split_tuples(tuples):
    memberships, grants = set(), []
    for key in tuples:
        if key["relation"] == "member" and key["object"].startswith("group:"):
            require(not key.get("condition") and key["user"].startswith("user:"),
                    "Unexpected conditional or nested group membership")
            memberships.add((key["user"], key["object"]))
        else:
            grants.append(key)
    return memberships, sorted(grants, key=digest)


def changes(review, current):
    source = review["source"]
    original, grants = split_tuples(source["tuples"])
    actual, live_grants = split_tuples(current)
    require(grants == live_grants, "Grants or other non-membership tuples changed. Keep traffic closed.")
    desired = {("user:" + row["subject_id"], "group:" + group)
               for row in review["mapping"] if row["enabled"]
               for group in source["users"][row["subject_id"]]["groups"]}
    # A retry can observe partial completion, but must never erase unreviewed
    # memberships or silently repair unexpected revocation of a retained right.
    require(original & desired <= actual <= original | desired, "Unreviewed membership drift")
    return sorted(actual - desired), sorted(desired - actual)


def check_directory(review):
    # Verify mapped users by exact ID, including disabled accounts. Also enumerate
    # the directory so an extra account cannot obtain a fresh binding on acceptance.
    migration.verify(review)
    issuer = review["source"]["issuer"]
    auth = "API-Key " + os.environ["RAUTHY_API_KEY"]
    # A group can hold an application grant even with no current members.
    groups = {group["name"] for group in migration.api(issuer + "groups", auth)}
    require(set(review["groups"]) <= groups, "Missing reviewed Rauthy group")
    admin = migration.api(issuer + "users/email/" + quote(os.environ["RAUTHY_ADMIN_EMAIL"], safe=""), auth)
    expected = {row["external_sub"] for row in review["mapping"]}
    require(admin["id"] not in expected and admin["enabled"] and set(admin.get("groups") or []) <= {"admin"}
            and "rauthy_admin" in admin["roles"], "Check the separate provider administrator")
    require(not any(t["user"] == "group:admin#member" for t in review["source"]["tuples"]),
            "The provider administrator group has an application grant")
    expected.add(admin["id"])
    cursor, seen, found = "", set(), set()
    while True:
        url = issuer + "users?page_size=100" + cursor
        request = Request(url, headers={"Authorization": auth})
        with build_opener(migration.NoRedirect).open(request, timeout=30) as response:
            entries = json.load(response)
            for entry in entries:
                require(entry["id"] not in found, "Duplicate directory entry")
                found.add(entry["id"])
            if response.status == 200:
                break
            token = response.headers.get("x-continuation-token")
            require(response.status == 206 and token and token not in seen, "Incomplete Rauthy directory")
            seen.add(token)
            cursor = "&continuation_token=" + quote(token, safe="")
    require(found == expected, "Unreviewed or missing Rauthy account")


def check_target(review, approved):
    source = review["source"]
    require(digest(review) == approved and not review["errors"], "Supply the final approved review digest")
    require(migration.endpoint("RAUTHY_AUTHORITY") == source["issuer"], "Wrong target issuer")
    require(os.environ["OPENFGA_STORE_ID"] == source["store"] and source["store"], "Wrong OpenFGA store")
    owners = [o.strip() for o in os.environ["OPENFGA_BOOTSTRAP_OWNER_SUB"].split(",") if o.strip()]
    require(owners == source["owners"], "Bootstrap owners changed")
    db = migration.database()
    require(not db["allocation"] and db["review"] == approved and db["bindings"] == review["mapping"],
            "Expected the frozen, applied mapping for this review")
    require(db["policies"] == source["policies"] and db["ownership"] == source["ownership"],
            "Ownership or policy assignments changed")
    enabled = {row["subject_id"] for row in review["mapping"] if row["enabled"]}
    require(source["local"].items() <= db["local"].items() and db["local"].keys() - source["local"].keys() <= enabled,
            "A GUID changed or an unexpected user appeared")
    require(any("admins" in source["users"][sub]["groups"] for sub in enabled),
            "No enabled FrostStream administrator")
    check_directory(review)
    return changes(review, migration.tuples())


def fga(path, body):
    store = quote(os.environ["OPENFGA_STORE_ID"], safe="")
    token = os.getenv("OPENFGA_API_TOKEN")
    if model := os.getenv("OPENFGA_AUTHORIZATION_MODEL_ID"):
        body["authorization_model_id"] = model
    return migration.api(migration.endpoint("OPENFGA_ENDPOINT").rstrip("/") + f"/stores/{store}/{path}",
                         "Bearer " + token if token else None, body)


def reconcile(remove, add):
    # Finish every revocation across every user before the first addition.
    for operation, pairs in (("deletes", remove), ("writes", add)):
        for index in range(0, len(pairs), 100):
            keys = [dict(user=user, relation="member", object=group) for user, group in pairs[index:index + 100]]
            fga("write", {operation: {"tuple_keys": keys}})


def accept(review, approved, admin):
    require(any(row["subject_id"] == admin and row["enabled"] and
                "admins" in review["source"]["users"][admin]["groups"] for row in review["mapping"]),
            "Use the reviewed subject of an independently tested administrator")
    result = fga("check", {"tuple_key": dict(user="user:" + admin, relation="grantee", object="capability_group:all"),
                           "consistency": "HIGHER_CONSISTENCY"})
    require(result["allowed"] is True, "Administrator does not have the all-endpoints grant")
    # Lock the same gate and map used by the importer. Only reviewed hex enters SQL.
    require(digest(review) == approved, "Review digest mismatch")
    data = json.dumps(review["mapping"]).encode().hex()
    changed = migration.sql(f"""
        BEGIN;
        {migration.CHECK}
        LOCK TABLE auth.external_identities IN SHARE ROW EXCLUSIVE MODE;
        WITH reviewed AS (
          SELECT * FROM json_populate_recordset(NULL::auth.external_identities,
             convert_from(decode('{data}','hex'),'UTF8')::json)
        )
        UPDATE auth.identity_allocation SET allowed=true
          WHERE singleton AND NOT allowed AND review_sha256='{approved}'
          AND NOT EXISTS (TABLE reviewed EXCEPT ALL TABLE auth.external_identities)
          AND NOT EXISTS (TABLE auth.external_identities EXCEPT ALL TABLE reviewed)
          RETURNING 1;
        COMMIT;
    """)
    require(changed == "1", "Allocation was not enabled. Check the mapping and gate.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("action", nargs="?", choices=["plan", "reconcile", "verify", "accept"], default="plan")
    parser.add_argument("--reviewed", required=True, help="SHA-256 of the final frozen review")
    parser.add_argument("--verified-admin", help="Stable FrostStream subject independently tested before acceptance")
    args = parser.parse_args()
    review = json.loads((args.folder / "review.json").read_text())
    remove, add = check_target(review, args.reviewed)
    print(f"Membership changes: {len(remove)} removals, {len(add)} additions")
    if args.action == "plan":
        return
    if args.action == "reconcile":
        reconcile(remove, add)
        remove, add = check_target(review, args.reviewed)
    require(not remove and not add, "Memberships do not match. Keep traffic closed.")
    if args.action == "accept":
        accept(review, args.reviewed, args.verified_admin)
        print("Verified conversion accepted. New identity allocation enabled.")
    else:
        print("Verified frozen conversion. New identity allocation remains disabled.")


if __name__ == "__main__":
    main()
