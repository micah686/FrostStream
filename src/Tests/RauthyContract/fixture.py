"""Disposable Rauthy and PostgreSQL containers for the loopback OIDC contract test."""
import base64
from contextlib import contextmanager, ExitStack
import json
from pathlib import Path
import secrets
import socket
import subprocess
from tempfile import TemporaryDirectory
import time
from urllib.request import ProxyHandler, Request, build_opener

RAUTHY = "ghcr.io/sebadob/rauthy:0.38.3@sha256:f49977b946078400e6e112cfea020d4d242b8fa6f99661dd7e9eef63cf36f69d"
POSTGRES = "postgres:18.3@sha256:7e32e9833a6fb1c92c32552794cb6ed569d51b445a54907d35fc112ef39684db"
_localhost = build_opener(ProxyHandler({}))


def free_port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def _docker(*args):
    return subprocess.check_output(["docker", *args], text=True).strip()


def _wait(container, probe):
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        if _docker("inspect", "-f", "{{.State.Running}}", container) != "true":
            raise RuntimeError("Provider fixture container exited during startup")
        try:
            if probe():
                return
        except OSError:
            pass
        time.sleep(0.5)
    raise TimeoutError("Provider fixture did not become ready")


class Provider:
    client_id = "froststream-bff"

    def __init__(self, port):
        self.host = f"localhost:{port}"
        self.issuer = f"http://{self.host}/auth/v1/"
        self.client_secret = secrets.token_hex(32)
        self._key = secrets.token_hex(32)
        self.directory_key = "directory$" + secrets.token_hex(32)
        self.users = {
            name: dict(email=f"{name}@example.test", password=secrets.token_hex(16), groups=groups)
            for name, groups in (("admin", ["admins", "users"]), ("member", ["users"]), ("none", []))
        }

    def _healthy(self):
        with _localhost.open(self.issuer + "health", timeout=2) as response:
            return response.status == 200

    def _api(self, path, method="GET", body=None):
        request = Request(self.issuer + path.lstrip("/"), method=method, headers={
            "Authorization": "API-Key probe$" + self._key,
            "Content-Type": "application/json",
        }, data=json.dumps(body).encode() if body is not None else None)
        with _localhost.open(request, timeout=60 if path == "/oidc/rotate_jwk" else 10) as response:
            return json.loads(response.read() or "null")

    def _provision(self, origin):
        # v0.38.3's bootstrap client schema omits default_aud. Set it via the client API.
        path = "/clients/" + self.client_id
        client = self._api(path)
        self._api(path, "PUT", dict(client, default_aud=["froststream-api"]))
        saved = self._api(path)
        for field, expected in {
            "confidential": True, "default_aud": ["froststream-api"],
            "redirect_uris": [origin + "/auth/callback"],
            "post_logout_redirect_uris": [origin + "/"],
            "challenges": ["S256"], "default_scopes": ["openid"],
            "access_token_alg": "RS256", "id_token_alg": "RS256",
        }.items():
            if saved.get(field) != expected:
                raise RuntimeError(f"Unexpected Rauthy client setting {field}")
        for user in self.users.values():
            directory = self._api("/users/email/" + user["email"])
            if sorted(directory.get("groups") or []) != sorted(user["groups"]):
                raise RuntimeError("Unexpected directory groups")
            user["id"] = directory["id"]
        if len({user["id"] for user in self.users.values()}) != len(self.users):
            raise RuntimeError("Directory identities overlap")

    def remove_groups(self, name):
        user = self.users[name]
        path = "/users/" + user["id"]
        self._api(path, "PUT", dict(self._api(path), groups=[]))
        if self._api(path).get("groups"):
            raise RuntimeError("Rauthy did not remove the user's groups")
        user["groups"] = []

    def revoke(self, name):
        self._api("/sessions/" + self.users[name]["id"], "DELETE")

    def _configure(self, folder, origin, db_password):
        (folder / "config.toml").write_text(f"""
[access]
cookie_mode = 'danger-insecure'
[bootstrap]
admin_email = "identity-admin@example.test"
password_plain = '{secrets.token_hex(32)}'
[cluster]
node_id = 1
secret_api = '{secrets.token_hex(32)}'
secret_raft = '{secrets.token_hex(32)}'
[database]
hiqlite = false
pg_host = 'db'
pg_user = 'rauthy'
pg_password = '{db_password}'
pg_db_name = 'rauthydb'
pg_tls = 'disable'
[encryption]
keys = ['fixture/{base64.b64encode(secrets.token_bytes(32)).decode()}']
key_active = 'fixture'
[lifetimes]
refresh_nbf_skew_duration = '65s'
[server]
scheme = 'http'
pub_url = '{self.host}'
port_http = 8080
metrics_enable = false
[webauthn]
rp_id = 'localhost'
rp_origin = 'http://{self.host}'
""")
        bootstrap = folder / "bootstrap"
        bootstrap.mkdir()
        (bootstrap / "clients.json").write_text(json.dumps([dict(
            id=self.client_id, secret={"Plain": self.client_secret}, enabled=True,
            redirect_uris=[origin + "/auth/callback"], post_logout_redirect_uris=[origin + "/"],
            flows_enabled=["authorization_code", "refresh_token"], challenges=["S256"],
            access_token_alg="RS256", id_token_alg="RS256", force_mfa=False,
            auth_code_lifetime=60, access_token_lifetime=75,
            scopes=["openid", "profile", "email", "groups"], default_scopes=["openid"],
        )]))
        (bootstrap / "groups.json").write_text(json.dumps([{"name": "admins"}, {"name": "users"}]))
        # On first boot an empty array becomes a group named "" in 0.38.3. Use null.
        (bootstrap / "users.json").write_text(json.dumps([
            dict(email=user["email"], given_name=name.title(), family_name="Fixture",
                 preferred_username=name, roles=["user"], groups=user["groups"] or None,
                 enabled=True, email_verified=True, password={"Plain": user["password"]})
            for name, user in self.users.items()
        ]))
        (bootstrap / "api_keys.json").write_text(json.dumps([dict(
            name="probe", secret={"Plain": self._key}, exp=int(time.time()) + 900,
            access=[dict(group="Clients", access_rights=["read", "update"]),
                    dict(group="Users", access_rights=["read", "update"]),
                    dict(group="Secrets", access_rights=["update"]),
                    dict(group="Sessions", access_rights=["delete"])],
        ), dict(name="directory", secret={"Plain": self.directory_key.split("$")[1]},
                access=[dict(group="Users", access_rights=["read"]), dict(group="Groups", access_rights=["read"])])]))
        # docker cp preserves modes. UID 10001 must be able to read the copies
        # even if the caller uses umask 077. The parent stays private (0700).
        bootstrap.chmod(0o755)
        for path in (folder / "config.toml", *bootstrap.glob("*.json")):
            path.chmod(0o644)


@contextmanager
def rauthy(origin, *, provider=None, import_folder=None):
    """Start a new isolated cluster, remove it even if the test fails."""
    with ExitStack() as stack:
        folder = Path(stack.enter_context(TemporaryDirectory()))
        password = secrets.token_hex(32)
        provider = provider or Provider(free_port())
        port = provider.host.split(":")[1]
        provider._configure(folder, origin, password)
        if import_folder:
            for name in ("groups.json", "users.json"):
                (folder / "bootstrap" / name).write_bytes((import_folder / name).read_bytes())
        env = folder / "db.env"
        env.write_text("POSTGRES_USER=rauthy\nPOSTGRES_DB=rauthydb\nPOSTGRES_PASSWORD=" + password)
        network = "froststream-oidc-" + secrets.token_hex(8)
        _docker("network", "create", network)
        stack.callback(_docker, "network", "rm", network)
        db = _docker("create", "--network", network, "--network-alias", "db",
                     "--tmpfs", "/var/lib/postgresql", "--env-file", str(env), POSTGRES)
        stack.callback(_docker, "rm", "-fv", db)
        _docker("start", db)
        _wait(db, lambda: subprocess.run(
            ["docker", "exec", db, "pg_isready", "-q", "-h", "127.0.0.1", "-U", "rauthy", "-d", "rauthydb"]
        ).returncode == 0)
        server = _docker("create", "--network", network, "-p", f"127.0.0.1:{port}:8080", RAUTHY)
        stack.callback(_docker, "rm", "-fv", server)
        for name in ("config.toml", "bootstrap"):
            _docker("cp", str(folder / name), server + ":/app/")
        _docker("start", server)
        _wait(server, provider._healthy)
        if not import_folder:
            provider._provision(origin)
        yield provider
