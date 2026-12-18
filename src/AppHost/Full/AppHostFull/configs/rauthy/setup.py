"""Private first boot and restart checks for the pinned Rauthy server."""
import base64
import ipaddress
import json
import os
from pathlib import Path
import re
import sys
import time
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener

env = os.environ
root = Path("/identity")
bootstrap = root / "bootstrap"
issuer = env["RAUTHY_AUTHORITY"]
public = urlsplit(issuer)
origin = env["FRONTEND_PUBLIC_ORIGIN"]
client_id = env["RAUTHY_CLIENT_ID"]
groups = {"admins", "users", "viewers", "owner"}
groups.update(g.strip() for g in env.get("RAUTHY_GROUPS", "").split(",") if g.strip())


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def client():
    return dict(name="FrostStream", client_uri=origin, enabled=True,
                redirect_uris=[origin + "/auth/callback"], post_logout_redirect_uris=[origin + "/"],
                flows_enabled=["authorization_code", "refresh_token"], challenges=["S256"],
                access_token_alg="RS256", id_token_alg="RS256", force_mfa=False,
                auth_code_lifetime=60, access_token_lifetime=300,
                scopes=["openid", "profile", "email", "groups"], default_scopes=["openid"])


def key(name, rights, exp=None):
    label, secret = env[name].split("$", 1)
    require(re.fullmatch(r"[a-zA-Z0-9_-]{2,24}", label) and re.fullmatch(r"[a-zA-Z0-9]{32,128}", secret),
            "Invalid API key format")
    return dict(name=label, secret={"Plain": secret}, exp=exp,
                access=[dict(group=g, access_rights=r) for g, r in rights.items()])


def write(path, data):
    temp = path.with_suffix(".tmp")
    temp.write_text(data if isinstance(data, str) else json.dumps(data))
    os.chown(temp, 10001, 10001)
    temp.replace(path)


def configure():
    os.umask(0o077)
    root.chmod(0o700)
    bootstrap.mkdir(exist_ok=True)
    for path in (root, bootstrap):
        os.chown(path, 10001, 10001)
    message = "Missing or invalid ENC_KEYS. Restore the original private installation settings and ENC_KEY_ACTIVE from escrow."
    active, _, material = env.get("ENC_KEYS", "").partition("/")
    try:
        key_bytes = base64.b64decode(material, validate=True)
    except ValueError:
        raise RuntimeError(message) from None
    require(active == env.get("ENC_KEY_ACTIVE") and re.fullmatch("[a-zA-Z0-9_-]{2,32}", active)
            and len(key_bytes) == 32, message)
    proxies = [ipaddress.ip_network(c.strip()) for c in env.get("RAUTHY_TRUSTED_PROXIES", "").split(",") if c.strip()]
    secure = public.scheme == "https"
    require(secure == bool(proxies) and all(c.prefixlen > 0 for c in proxies), "Invalid proxy network configuration")
    require(all(re.fullmatch("[a-zA-Z0-9_/-]{2,64}", g) for g in groups), "Invalid group")
    first = not (root / "verified").exists()
    settings = {
        "access": dict(cookie_mode="host" if secure else "danger-insecure"),
        "bootstrap": dict(bootstrap_dir=str(bootstrap), reconcile=True),
        "cluster": dict(node_id=1, secret_api=env["RAUTHY_CLUSTER_API_SECRET"],
                        secret_raft=env["RAUTHY_CLUSTER_RAFT_SECRET"]),
        "database": dict(hiqlite=False, pg_host="postgres", pg_user="rauthy",
                         pg_password=env["RAUTHY_DB_PASSWORD"], pg_db_name="rauthydb", pg_tls="disable"),
        "encryption": dict(keys=[env["ENC_KEYS"]], key_active=active),
        "lifetimes": dict(refresh_nbf_skew_duration="65s"),
        "mfa": dict(admin_force_mfa=False),
        "server": dict(scheme="http", pub_url=public.netloc, port_http=8080, metrics_enable=False,
                       proxy_mode=secure, trusted_proxies=list(map(str, proxies))),
        "user_registration": dict(enable=False),
        "webauthn": dict(rp_id=public.hostname, rp_origin=f"{public.scheme}://{public.netloc}" + (":443" if public.port is None else "")),
    }
    if first:
        admin, operator = env["RAUTHY_ADMIN_EMAIL"], env["RAUTHY_OPERATOR_EMAIL"]
        require(admin.lower() != operator.lower(), "Separate administration and operator accounts required")
        settings["bootstrap"].update(admin_email=admin, password_plain=env["RAUTHY_ADMIN_PASSWORD"])
        write(bootstrap / "users.json", [dict(email=operator, given_name="Operator", roles=["user"],
              groups=["admins"], enabled=True, email_verified=True, password={"Plain": env["RAUTHY_OPERATOR_PASSWORD"]})])
        keys = [key("RAUTHY_DIRECTORY_API_KEY", {"Users": ["read"], "Groups": ["read"]}),
                key("RAUTHY_VERIFY_API_KEY", {"Clients": ["read"]}),
                key("RAUTHY_PROVISION_API_KEY", {"Clients": ["update"]}, int(time.time()) + 900)]
        require(len({k["name"] for k in keys}) == 3, "Overlapping API keys")
        write(bootstrap / "api_keys.json", keys)
    write(bootstrap / "groups.json", [dict(name=g) for g in sorted(groups - {"admin", "user"})])
    write(bootstrap / "clients.json", [dict(client(), id=client_id, secret={"Plain": env["RAUTHY_CLIENT_SECRET"]})])
    write(root / "config.toml", "".join(
        f"[{section}]\n" + "".join(f"{k} = {json.dumps(v)}\n" for k, v in entries.items())
        for section, entries in settings.items()))


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def request(path, credential=None, body=None):
    base = issuer if public.scheme == "https" else "http://rauthy:8080/auth/v1/"
    headers = {"Content-Type": "application/json"}
    if credential:
        headers["Authorization"] = "API-Key " + env[credential]
    req = Request(base + path, headers=headers, data=json.dumps(body).encode() if body else None,
                  method="PUT" if body else "GET")
    with build_opener(NoRedirect).open(req, timeout=5) as response:
        return json.loads(response.read() or "null")


def verify():
    for attempt in range(90):
        try:
            request("health")
            break
        except OSError:
            if attempt == 89:
                raise RuntimeError("Rauthy health check timed out")
            time.sleep(2)
    discovery = request(".well-known/openid-configuration")
    require(discovery["issuer"] == issuer and discovery["jwks_uri"] == issuer + "oidc/certs"
            and discovery["token_endpoint"] == issuer + "oidc/token"
            and discovery["authorization_endpoint"] == issuer + "oidc/authorize", "Unexpected discovery document")
    require(any(k.get("alg") == "RS256" and k.get("kty") == "RSA" and k.get("kid") and k.get("e")
                and len(k.get("n", "")) >= 342 for k in request("oidc/certs")["keys"]), "Missing RS256 signing key")
    directory = "RAUTHY_DIRECTORY_API_KEY"
    require(groups <= {g["name"] for g in request("groups", directory)}, "Missing managed groups")
    path = "clients/" + client_id
    current = request(path, "RAUTHY_VERIFY_API_KEY")
    audience = [env["AUTH_API_AUDIENCE"]]
    if current.get("default_aud") != audience:
        request(path, "RAUTHY_PROVISION_API_KEY", dict(current, default_aud=audience))
        current = request(path, "RAUTHY_VERIFY_API_KEY")
    for field, expected in dict(client(), confidential=True, default_aud=audience).items():
        actual = current.get(field)
        if isinstance(expected, list) and isinstance(actual, list):
            actual, expected = sorted(actual), sorted(expected)
        require(actual == expected, "Unexpected client setting " + field)
    if not (root / "verified").exists():
        from urllib.parse import quote
        operator = request("users/email/" + quote(env["RAUTHY_OPERATOR_EMAIL"], safe=""), directory)
        require(operator["enabled"] and "admins" in operator["groups"] and operator["roles"] == ["user"],
                "Initial operator verification failed")
        for filename in ("users.json", "api_keys.json"):
            (bootstrap / filename).unlink(missing_ok=True)
        config = root / "config.toml"
        write(config, "".join(line for line in config.read_text().splitlines(True)
                              if not line.startswith("password_plain = ")))
        write(root / "verified", "ok")
    print("Rauthy discovery, signing keys, groups and client verified")


if __name__ == "__main__":
    try:
        {"configure": configure, "verify": verify}[sys.argv[1]]()
    except RuntimeError as exc:
        sys.exit(str(exc))
    except HTTPError as exc:
        sys.exit(f"Rauthy API returned HTTP {exc.code}")
    except Exception as exc:
        sys.exit(f"Rauthy setup failed ({type(exc).__name__})")
