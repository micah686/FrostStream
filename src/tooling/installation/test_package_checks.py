"""Offline regression checks for generated package inputs."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import yaml


class PackageChecks(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.package = Path(temp.name)
        self.env = self.package / ".env"
        self.env.write_text(f"LITE_BINDMOUNT_0='{self.package}/data'\n")
        self.env.chmod(0o600)
        self.data = {"type": "bind", "source": "${LITE_BINDMOUNT_0}", "target": "/data"}
        self.services = {
            "lite": {
                "environment": {"Search__Lucene__Path": "/search"},
                "healthcheck": {"test": ["CMD", "true"]},
                "volumes": [self.data, {"type": "volume", "source": "search", "target": "/search"}],
                "deploy": {"resources": {"limits": {"memory": "4g"}}},
            },
            "frontend": {"ports": ["127.0.0.1:25000:25000"], "healthcheck": {"test": ["CMD", "/readyz"]}},
            "pot-provider": {},
        }

    def check(self, *, accepted=True):
        (self.package / "docker-compose.yaml").write_text(yaml.safe_dump({"services": self.services}))
        script = Path(__file__).with_name("check-package.py")
        result = subprocess.run([sys.executable, script, "Lite", self.package],
                                capture_output=True, text=True)
        self.assertEqual(result.returncode == 0, accepted, result.stderr)

    def test_provider_free_lite_and_private_files(self):
        self.check()
        for key in ("RAUTHY_CLIENT_SECRET", "ENC_KEYS"):
            self.env.write_text(key + "=unexpected\n")
            self.check(accepted=False)
        self.env.write_text("")
        self.env.chmod(0o644)
        self.check(accepted=False)

    def test_provider_mount_image_and_environment_are_rejected(self):
        for item in ({"image": "ghcr.io/sebadob/rauthy"}, {"volumes": [{"source": "rauthy-data"}]},
                     {"environment": {"Issuer": "https://rauthy.example.test/"}}):
            self.services["pot-provider"] = item
            self.check(accepted=False)

    def test_lite_requires_embedded_search_path(self):
        self.services["lite"]["environment"]["Search__Lucene__Path"] = "/data"
        self.check(accepted=False)

    def test_unresolved_or_external_bind_fails(self):
        self.check()
        self.env.write_text("")
        self.check(accepted=False)
        self.env.write_text("LITE_BINDMOUNT_0=../outside\n")
        self.check(accepted=False)
