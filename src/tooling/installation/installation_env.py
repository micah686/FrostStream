"""Write a private set of fresh installation credentials exactly once."""
import base64
import os
from pathlib import Path
import re
import secrets

ROOT = Path(__file__).resolve().parents[2]


def create_environment(edition, path, live_chat=False, frontend_port=None, rauthy_port=None,
                       *, public_origin=None, authority=None, trusted_proxies=None, admin_email=None,
                       operator_email=None, groups=None):
    folder = path.parent
    template = ROOT / ("AppHost/Lite/AppHostLite/lite-development.env" if edition == "Lite"
                       else "Shared/Hosting/AppHostCommon/aspire-development.env")
    values = dict(FROSTSTREAM_DEV_TOOLS="false", LIVE_CHAT_ENABLED=str(live_chat).lower(),
                  FROSTSTREAM_STORAGE_ROOT=str(folder / "data"), FROSTSTREAM_BACKUP_ROOT=str(folder / "backups"),
                  FROSTSTREAM_OPENBAO_BOOTSTRAP_ROOT=str(folder / "openbao-bootstrap"), Deployment__Mode=edition)
    for port in (frontend_port, rauthy_port):
        if port is not None and not 1 <= port <= 65535:
            raise ValueError("Port must be 1–65535")
    if frontend_port:
        values.update(PORT_FRONTEND=str(frontend_port), FRONTEND_PUBLIC_ORIGIN=f"http://localhost:{frontend_port}")
    if any((authority, public_origin, trusted_proxies)):
        if not all((authority, public_origin, trusted_proxies, admin_email, operator_email)):
            raise ValueError("HTTPS publication requires both origins, trusted proxy CIDRs and both account emails")
        values.update(FROSTSTREAM_PRODUCTION="true", ENABLE_HTTPS="true", RAUTHY_AUTHORITY=authority,
                      RAUTHY_TRUSTED_PROXIES=trusted_proxies, FRONTEND_PUBLIC_ORIGIN=public_origin)
    for name, value in (("RAUTHY_ADMIN_EMAIL", admin_email), ("RAUTHY_OPERATOR_EMAIL", operator_email),
                        ("RAUTHY_GROUPS", groups)):
        if value:
            values[name] = value
    if any(re.search(r"""[\r\n'"$#]""", v) for v in
           (authority, public_origin, trusted_proxies, admin_email, operator_email, groups) if v):
        raise ValueError("Unsupported character in identity settings")
    if edition == "Full":
        active = "froststream"
        values.update(ENC_KEY_ACTIVE=active, ENC_KEYS=active + "/" + base64.b64encode(secrets.token_bytes(32)).decode())
        if rauthy_port:
            values["PORT_RAUTHY"] = str(rauthy_port)
        for name in ("directory", "provision", "verify"):
            # DotNetEnv and Compose both preserve literal dollar signs in single quotes.
            values[f"RAUTHY_{name.upper()}_API_KEY"] = f"'{name}${secrets.token_hex(32)}'"
    elif any((rauthy_port, authority, admin_email, operator_email, groups)):
        raise ValueError("Identity settings apply to Full only")
    lines = []
    for line in template.read_text().splitlines():
        if match := re.match(r"([A-Z][A-Z0-9_]+)=", line):
            name = match[1]
            if name not in values and name not in ("RAUTHY_ADMIN_PASSWORD", "RAUTHY_OPERATOR_PASSWORD") and any(word in name for word in ("PASSWORD", "SECRET", "TOKEN", "API_KEY")):
                values[name] = secrets.token_hex(32)
            if name in values:
                line = name + "=" + values.pop(name)
        lines.append(line)
    lines.extend(f"{name}={value}" for name, value in values.items())
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    with os.fdopen(fd, "w") as output:
        output.write("\n".join(lines) + "\n")
