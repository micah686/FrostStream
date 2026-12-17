"""Offline failure cases for the frozen conversion. No external services required."""
import os
from unittest import TestCase
from unittest.mock import patch

import cutover
import import_identities as migration


def member(subject, group):
    return dict(user="user:" + subject, relation="member", object="group:" + group)


class CutoverTests(TestCase):
    def setUp(self):
        self.grant = dict(user="group:admins#member", relation="grantee", object="capability_group:all")
        self.original = [self.grant, member("alice", "admins"), member("bob", "admins"), member("off", "admins")]
        issuer = "https://identity.example.test/auth/v1/"
        people = {"alice": {"groups": ["admins"]}, "bob": {"groups": ["users"]}, "off": {"groups": ["admins"]}}
        source = dict(issuer=issuer, users=people, tuples=self.original, owners=[], store="store", policies=[],
                      ownership=[dict(owner_subject="alice", resource="playlists", total=1)], local={"alice": "guid"})
        self.rows = [dict(subject_id=sub, enabled=sub != "off", external_sub=sub * 6) for sub in people]
        self.review = dict(source=source, mapping=self.rows, groups=["admins", "users", "empty"], errors=[])
        self.digest = migration.digest(self.review)
        self.db = dict(allocation=False, review=self.digest, bindings=self.rows, policies=[], ownership=source["ownership"],
                       local=source["local"])
        settings = patch.dict(os.environ, OPENFGA_STORE_ID="store", OPENFGA_BOOTSTRAP_OWNER_SUB="",
                              RAUTHY_AUTHORITY=issuer, RAUTHY_API_KEY="fake", RAUTHY_ADMIN_EMAIL="app@example.test")
        settings.start()
        self.addCleanup(settings.stop)

    def test_disabled_and_stale_memberships_are_removed_and_interrupted_work_resumes(self):
        remove, add = cutover.changes(self.review, self.original)
        self.assertEqual(remove, [("user:bob", "group:admins"), ("user:off", "group:admins")])
        self.assertEqual(add, [("user:bob", "group:users")])
        self.assertEqual(cutover.changes(self.review, self.original[:-1]), (remove[:1], add))
        self.assertEqual(cutover.changes(self.review, self.original[:2] + [member("bob", "users")]), ([], []))

    def test_refuse_unreviewed_grant_or_membership_drift(self):
        for live in (self.original[1:], self.original[:1], self.original + [member("bob", "other")],
                     self.original + [dict(member("bob", "users"), condition={"name": "limited"})],
                     self.original + [dict(member("alice", "admins"), user="group:other#member")]):
            with self.subTest(live=live), self.assertRaises(ValueError):
                cutover.changes(self.review, live)

    def test_batches_finish_revocations_before_additions(self):
        pairs = [(f"user:{i}", "group:old") for i in range(101)]
        with patch.object(cutover, "fga") as write:
            cutover.reconcile(pairs, [("user:alice", "group:new")])
        bodies = [call.args[1] for call in write.call_args_list]
        self.assertEqual([list(body) for body in bodies], [["deletes"], ["deletes"], ["writes"]])
        self.assertEqual([len(next(iter(body.values()))["tuple_keys"]) for body in bodies], [100, 1, 1])

    def test_gate_bindings_and_ownership_are_checked_before_any_network_mutation(self):
        for change in [dict(allocation=True), dict(review="other"), dict(bindings=self.rows[:-1]),
                       dict(local={"alice": "changed"}), dict(local={"alice": "guid", "off": "new"}),
                       dict(ownership=[]), dict(policies=[{}])]:
            with self.subTest(change=change), patch.object(migration, "database", return_value=dict(self.db, **change)), \
                    self.assertRaises(ValueError):
                cutover.check_target(self.review, self.digest)
        with self.assertRaises(ValueError):
            cutover.check_target(self.review, "other")
        with patch.dict(os.environ, RAUTHY_AUTHORITY="https://invalid.test/auth/v1/"), self.assertRaises(ValueError):
            cutover.check_target(self.review, self.digest)

    def test_new_local_profile_only_for_an_enabled_mapped_user(self):
        db = dict(self.db, local={"alice": "guid", "bob": "new"})
        with patch.object(migration, "database", return_value=db), patch.object(cutover, "check_directory"), \
                patch.object(migration, "tuples", return_value=self.original):
            self.assertEqual(cutover.check_target(self.review, self.digest), cutover.changes(self.review, self.original))

    def test_missing_group_without_current_members_blocks_conversion(self):
        groups = [{"name": "admins"}, {"name": "users"}]
        with patch.object(migration, "verify"), patch.object(migration, "api", return_value=groups):
            with self.assertRaisesRegex(ValueError, "Missing reviewed Rauthy group"):
                cutover.check_directory(self.review)

    def test_no_extra_directory_account_can_receive_a_new_identity(self):
        admin = dict(id="provider", enabled=True, groups=["admin"], roles=["rauthy_admin"])
        def directory(url, auth):
            return [dict(name=g) for g in self.review["groups"]] if url.endswith("/groups") else admin

        with patch.object(migration, "verify"), patch.object(migration, "api", side_effect=directory), \
                patch.object(cutover, "build_opener") as opener, patch.object(cutover.json, "load") as read:
            response = opener.return_value.open.return_value.__enter__.return_value
            response.status = 200
            expected = [admin] + [{"id": row["external_sub"]} for row in self.rows]
            read.return_value = expected
            cutover.check_directory(self.review)
            for invalid in (expected[:-1], expected + [admin], expected + [{"id": "extra"}]):
                read.return_value = invalid
                with self.assertRaises(ValueError):
                    cutover.check_directory(self.review)

    def test_admin_must_be_enabled_and_have_effective_grant(self):
        with patch.object(cutover, "fga", return_value={"allowed": False}) as check, patch.object(migration, "sql") as sql:
            for subject in (None, "off", "bob", "alice"):
                with self.assertRaises(ValueError):
                    cutover.accept(self.review, self.digest, subject)
            check.assert_called_once()
            sql.assert_not_called()
