"""Exercise the published identity graph in an isolated Compose project."""
import json
from pathlib import Path
import secrets
import subprocess
import tempfile
import time
from urllib.error import HTTPError
from urllib.request import Request, urlopen

import yaml
from fixture import free_port, POSTGRES, RAUTHY


def run(folder, subnet=None):
    tls = subnet is not None
    spec = yaml.safe_load((folder / "docker-compose.yaml").read_text())
    services = spec["services"]
    assert not any("authentik" in name for name in services)
    assert services["rauthy"]["image"] == RAUTHY.split(":0.38.3")[0] + "@" + RAUTHY.split("@")[1]
    assert services["webapi"]["depends_on"]["rauthy-verify"]["condition"] == "service_completed_successfully"
    web = services["webapi"]["environment"]
    assert web["Auth__Authority"] == web["Auth__PublicAuthority"] == "${RAUTHY_AUTHORITY}"
    assert web["Auth__RequireHttpsMetadata"] == web["Auth__SecureCookies"] == str(tls).lower()
    if tls:
        assert "Auth__LoopbackBackchannel" not in web and web["DOTNET_ENVIRONMENT"] == "Production"
    else:
        assert web["Auth__LoopbackBackchannel"] == "http://rauthy:8080"
    for service in services.values():
        if build := service.get("build"):
            assert (Path(build["context"]) / build["dockerfile"]).is_file()
        for volume in service.get("volumes", []):
            if volume["type"] == "bind" and "${" not in volume["source"]:
                assert Path(volume["source"]).exists(), volume["target"]
    variables = dict(line.split("=", 1) for line in (folder / ".env").read_text().splitlines() if "=" in line)
    values = {k: v.strip("'") for k, v in variables.items()}
    inputs = dict(line.split("=", 1) for line in (folder / "installation.env").read_text().splitlines()
                  if "=" in line and not line.startswith("#"))
    for name, raw in (inputs | values).items():
        value = raw.strip("'")
        if name.endswith(("_SECRET", "_PASSWORD", "_API_KEY", "_TOKEN", "ENC_KEYS")) and value:
            for file in ("publish.log", "docker-compose.yaml"):
                assert value not in (folder / file).read_text()
            assert value not in str(services["frontend"])
            if (name.startswith("RAUTHY_") or name == "ENC_KEYS") and name not in ("RAUTHY_CLIENT_SECRET", "RAUTHY_DIRECTORY_API_KEY"):
                assert "${" + name + "}" not in str(web)
    issuer = values["RAUTHY_AUTHORITY"]
    assert issuer == "https://issuer.test/auth/v1/" if tls else issuer.startswith("http://localhost:")
    # Only the identity services are needed. Use the upstream PostgreSQL base with no backup mounts.
    graph = {name: services[name] for name in ("postgres-init", "rauthy-configure", "rauthy", "rauthy-verify")}
    for service in graph.values():
        service.pop("networks", None)
    graph["postgres"] = dict(image=POSTGRES, environment={"POSTGRES_PASSWORD": "${POSTGRES_PASSWORD}",
                             "POSTGRES_USER": "${POSTGRES_USER}"}, tmpfs=["/var/lib/postgresql"],
                             healthcheck=dict(test=["CMD", "pg_isready", "-h", "127.0.0.1", "-U", "${POSTGRES_USER}"],
                                              interval="1s", retries=40))
    path = folder / ("tls.yaml" if tls else "probe.yaml")
    project_spec = dict(services=graph, volumes={"froststream-rauthy-config": {}})
    if tls:
        graph["rauthy"].pop("ports", None)
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                        "-keyout", folder / "key.pem", "-out", folder / "cert.pem", "-subj", "/CN=issuer.test",
                        "-addext", "subjectAltName=DNS:issuer.test"], check=True, stderr=subprocess.DEVNULL)
        project_spec["networks"] = {"default": {"ipam": {"config": [{"subnet": subnet + ".0/24"}]}}}
        proxy = Path(__file__).with_name("tls_proxy.py").resolve()
        graph["proxy"] = dict(image=graph["rauthy-verify"]["image"], command=["python", "/proxy.py"],
                              volumes=[f"{proxy}:/proxy.py:ro", "./key.pem:/key.pem:ro", "./cert.pem:/cert.pem:ro"],
                              networks={"default": {"aliases": ["issuer.test"], "ipv4_address": subnet + ".10"}})
        verify = graph["rauthy-verify"]
        verify["environment"]["SSL_CERT_FILE"] = "/cert.pem"
        verify["volumes"].append("./cert.pem:/cert.pem:ro")
        verify["depends_on"]["proxy"] = {"condition": "service_started"}
    path.write_text(yaml.safe_dump(project_spec))
    project = "fs-deploy-" + secrets.token_hex(6)

    def compose(*args, **kwargs):
        return subprocess.run(["docker", "compose", "-p", project, "-f", path, *args], cwd=folder,
                              text=True, check=True, stdout=subprocess.PIPE, **kwargs).stdout.strip()

    def api(path, key=None, body=None):
        headers = {"Content-Type": "application/json"}
        if key:
            headers["Authorization"] = "API-Key " + values[key]
        with urlopen(Request(issuer + path, headers=headers, method="PUT" if body else "GET",
                             data=json.dumps(body).encode() if body else None), timeout=10) as response:
            return json.loads(response.read() or "null")

    def start():
        compose("up", "-d", "rauthy-verify")
        for _ in range(60):
            status = json.loads(compose("ps", "-a", "--format", "json", "rauthy-verify"))
            if status["State"] == "exited":
                if status["ExitCode"]:
                    raise RuntimeError(compose("logs", "--no-log-prefix", "rauthy-verify"))
                return
            time.sleep(1)
        raise RuntimeError("Rauthy did not become ready")

    try:
        if tls:
            start()
            # Trust only the private test CA. A missing trust anchor must fail TLS.
            probe = "import urllib.request; urllib.request.urlopen('https://issuer.test/auth/v1/health')"
            try:
                compose("run", "--no-deps", "--rm", "-e", "SSL_CERT_FILE=/absent", "rauthy-verify",
                        "python", "-c", probe, stderr=subprocess.PIPE)
            except subprocess.CalledProcessError as error:
                assert "CERTIFICATE_VERIFY_FAILED" in error.stderr
            else:
                raise AssertionError("Untrusted certificate accepted")
            print("PASS HTTPS issuer, trusted proxy and certificate validation", flush=True)
            return

        # Interrupt after first boot. The next up must finish the audience update.
        compose("up", "-d", "rauthy")
        for _ in range(60):
            try:
                api("health")
                break
            except OSError:
                time.sleep(1)
        else:
            raise RuntimeError("Cold start timed out")
        compose("stop", "rauthy")
        start()
        for key in ("RAUTHY_DIRECTORY_API_KEY", "RAUTHY_VERIFY_API_KEY", "RAUTHY_PROVISION_API_KEY"):
            actual = compose("run", "--no-deps", "--rm", "rauthy-verify", "printenv", key)
            assert actual == values[key] and actual.count("$") == 1
        keys = api("oidc/certs")
        directory = "RAUTHY_DIRECTORY_API_KEY"
        operator = api("users/email/operator@example.test", directory)
        assert operator["groups"] == ["admins"] and operator["roles"] == ["user"]
        try:
            api("users/" + operator["id"], directory, dict(operator, groups=[]))
        except HTTPError as error:
            assert error.code in (401, 403)
        else:
            raise AssertionError("Directory key was allowed to change memberships")
        print("PASS cold start, interrupted provisioning and credentials", flush=True)
        compose("stop", "rauthy")

        # An out-of-band SQL change bypasses Rauthy's caches. Recreate its container after this edit.
        compose("rm", "-f", "rauthy")

        def sql(query):
            return compose("exec", "-T", "postgres", "psql", "-XqAt", "-v", "ON_ERROR_STOP=1",
                           "-U", values["POSTGRES_USER"], "-d", "rauthydb", "-c", query)

        # Simulate an operator demotion, configuration drift and expiry of the setup credential.
        password = "SELECT md5(password) FROM users WHERE email='operator@example.test'"
        before = sql(password)
        sql("""UPDATE users SET groups='users' WHERE email='operator@example.test';
               DELETE FROM groups WHERE name='viewers';
               UPDATE clients SET name='drift' WHERE id='froststream-bff';
               DELETE FROM api_keys WHERE name='provision';""")
        start()
        assert before and before == sql(password)
        assert keys == api("oidc/certs")
        assert api("users/" + operator["id"], directory)["groups"] == ["users"]
        print("PASS restart repaired managed settings and retained demotion, password and signing keys", flush=True)
    finally:
        compose("down", "-v", "--remove-orphans")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        folder = Path(temp) / "full"
        package = Path(__file__).resolve().parents[1] / "installation/package.py"
        subprocess.run(["python3", package, "Full", folder, "--frontend-port", str(free_port()),
                        "--rauthy-port", str(free_port())], check=True)
        run(folder)
        subnet = f"10.{secrets.randbelow(240)}.{secrets.randbelow(255)}"
        secure = Path(temp) / "secure"
        subprocess.run(["python3", package, "Full", secure, "--public-origin", "https://stream.test",
                        "--authority", "https://issuer.test/auth/v1/", "--trusted-proxies", subnet + ".10/32",
                        "--admin-email", "admin@example.test", "--operator-email", "owner@example.test",
                        "--groups", "moderators"], check=True)
        run(secure, subnet)
