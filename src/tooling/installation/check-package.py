#!/usr/bin/env python3
"""Read-only validation of generated fresh-install artifacts and optional runtime probes."""
import argparse
import json
import re
from pathlib import Path
import sys
import urllib.request

import yaml

ROOT = Path(__file__).resolve().parents[2]


def check_paths(edition, package, spec, variables):
    writable = {
        "/data": "LITE_BINDMOUNT_0",
        "/backups": "FROSTSTREAM_BACKUP_ROOT",
        "/bootstrap": "FROSTSTREAM_OPENBAO_BOOTSTRAP_ROOT",
        "/backup-sources/openbao-keys": "FROSTSTREAM_OPENBAO_BOOTSTRAP_ROOT",
    }
    for name, service in spec["services"].items():
        if build := service.get("build"):
            context = (package / build["context"]).resolve()
            expected = ROOT.parent if build["dockerfile"].startswith("src/") else ROOT
            if context != expected:
                sys.exit(f"{edition}/{name}: unexpected build context {context}")
            dockerfile = (context / build["dockerfile"]).resolve()
            if not dockerfile.is_relative_to(context) or not dockerfile.is_file():
                sys.exit(f"{edition}/{name}: missing or external Dockerfile {dockerfile}")
        for mount in service.get("volumes", []):
            if mount.get("type") != "bind":
                continue
            source = mount["source"]
            match = re.fullmatch(r"\$\{(\w+)(?::-(.+))?\}", source)
            if match:
                key, fallback = match.groups()
                value = variables.get(key, "").strip("'\"") or fallback
                if not value or writable.get(mount["target"]) != key:
                    sys.exit(f"{edition}/{name}: unexpected or unresolved bind {key}")
                path = (package / value).resolve()
                if not path.is_relative_to(package) and not path.is_relative_to(ROOT / ".artifacts"):
                    sys.exit(f"{edition}/{name}: external writable bind {path}")
            else:
                path = (package / source).resolve()
                if not path.is_relative_to(ROOT) or not path.exists():
                    sys.exit(f"{edition}/{name}: missing or external bind input {path}")


def check_lite(base):
    results = []
    for path in ('/', '/healthz', '/api/system/capabilities', '/api/auth/me', '/api/auth/config'):
        with urllib.request.urlopen(base + path, timeout=10) as response:
            content_type = response.headers.get_content_type()
            body = response.read()
            if path.startswith('/api/'):
                if content_type != 'application/json':
                    raise ValueError(f'{path}: expected JSON, received {content_type}')
                payload = json.loads(body)
                if path.endswith('/capabilities'):
                    if payload['deploymentMode'] != 'Lite' or payload['accessManagement']['enabled']:
                        raise ValueError('Unexpected Lite edition/access-management capabilities')
                    if payload['backups']['provider'] != 'SQLite' or not payload['integrations']['search']:
                        raise ValueError('Missing SQLite backup/search capability')
                elif path.endswith('/me'):
                    if payload['mode'] != 'single-user' or payload['authenticated'] is not True:
                        raise ValueError('Packaged Lite did not authenticate the local identity')
                    if payload['profile']['name'] != 'Admin' or 'admins' not in payload['profile']['groups']:
                        raise ValueError('Local identity is missing Admin privileges')
                elif payload['mode'] != 'single-user':
                    raise ValueError('Unexpected Lite authentication mode')
            elif path == '/' and (content_type != 'text/html' or b'<html' not in body.lower()):
                raise ValueError('Frontend did not serve the application HTML')
            results.append({'path': path, 'status': response.status, 'contentType': content_type})
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('edition', choices=['Lite', 'Full'])
    parser.add_argument('package', type=Path)
    parser.add_argument('--live-chat', action='store_true')
    parser.add_argument('--base-url')
    args = parser.parse_args()
    if not __debug__:
        parser.error("Package verification requires Python assertions")
    spec = yaml.safe_load((args.package/'docker-compose.yaml').read_text())
    services = spec['services']
    # Ignore the name of the checkout when looking for provider paths in bind mounts.
    graph = json.dumps(spec).replace(str(Path(__file__).resolve().parents[3]), "").lower()
    assert ('clickhouse' in services) == args.live_chat
    assert all(not item.get('external') and not item.get('name') for item in spec.get('volumes', {}).values()), 'Volumes must be installation/project scoped'
    path = args.package / '.env'
    assert path.is_file() and path.stat().st_mode & 0o077 == 0, 'Private .env permissions required'
    entries = dict(line.split('=', 1) for line in path.read_text().splitlines()
                   if '=' in line and not line.lstrip().startswith('#'))
    private = {k: v.strip("'\"") for k, v in entries.items()}
    if args.edition == 'Lite':
        assert not any('rauthy' in key.lower() or key in ('ENC_KEYS', 'ENC_KEY_ACTIVE') for key in entries)
    else:
        for key in ('ENC_KEYS', 'RAUTHY_DB_PASSWORD', 'RAUTHY_CLIENT_SECRET', 'RAUTHY_DIRECTORY_API_KEY',
                    'RAUTHY_CLUSTER_API_SECRET', 'RAUTHY_CLUSTER_RAFT_SECRET', 'RAUTHY_VERIFY_API_KEY'):
            assert private.get(key), f'Missing {key} in .env. Restore original settings from escrow.'
    check_paths(args.edition, args.package.resolve(), spec, private)
    if args.edition == 'Lite':
        assert services['lite']['environment']['Search__Lucene__Path'] == '/search'
        assert set(services) == {'lite', 'frontend', 'pot-provider'} | ({'clickhouse'} if args.live_chat else set())
        assert all(name not in graph for name in ("typesense", "rauthy", "enc_keys", "enc_key_active"))
        mounts = {v['target']: v['source'] for v in services['lite']['volumes']}
        assert mounts['/data'] != mounts['/search']
        assert not services['lite'].get('ports')
        assert all(str(port).startswith('127.0.0.1:') for port in services['frontend']['ports'])
        assert services['lite']['healthcheck']
        assert services['lite']['deploy']['resources']['limits']['memory'] == '4g'
    else:
        assert {'postgres', 'postgres-init', 'backup-init', 'backupservice', 'openbao', 'openbao-bootstrap', 'rauthy', 'rauthy-configure', 'rauthy-verify', 'openfga', 'nats', 'typesense', 'databridge', 'webapi'} <= set(services)
        scripts = ROOT / 'AppHost/Full/AppHostFull/scripts'
        for name, script in {
            'backup-init': 'backup/initialize.sh',
            'postgres-init': 'postgres/initialize.sh',
            'openbao-bootstrap': 'openbao/bootstrap.sh',
            'rauthy-configure': 'rauthy/setup.py',
            'rauthy-verify': 'rauthy/setup.py',
        }.items():
            expected = scripts / script
            assert expected.is_file() and any(
                mount.get('type') == 'bind' and mount.get('read_only')
                and mount['target'] == '/' + expected.name
                and (args.package / mount['source']).resolve() == expected
                for mount in services[name]['volumes']
            ), f'{name} requires a read-only mount of {script}'
        active = services['rauthy-configure']['environment']['ENC_KEY_ACTIVE']
        assert private['ENC_KEYS'].startswith(active + '/'), 'Missing active encryption key'
        assert re.fullmatch(r'ghcr.io/sebadob/rauthy(?::[^@]+)?@sha256:[0-9a-f]{64}', services['rauthy']['image'])
        assert services['rauthy-configure']['environment']['ENC_KEYS'] == '${ENC_KEYS}'
        web = services['webapi']['environment']
        assert web['Auth__ClientSecret'] == '${RAUTHY_CLIENT_SECRET}'
        assert web['Rauthy__DirectoryApiKey'] == '${RAUTHY_DIRECTORY_API_KEY}'
        assert not any(secret in json.dumps(web) for secret in
                       ('ENC_KEYS', 'RAUTHY_ADMIN_PASSWORD', 'RAUTHY_DB_PASSWORD', 'RAUTHY_PROVISION_API_KEY', 'RAUTHY_VERIFY_API_KEY'))
        for job, consumers in {
            'backup-init': ('postgres', 'backupservice'),
            'postgres-init': ('rauthy-configure', 'openfga-migrate', 'databridge'),
            'openbao-bootstrap': ('databridge', 'webapi', 'worker'),
            'openfga-migrate': ('openfga',),
            'rauthy-configure': ('rauthy',),
            'rauthy-verify': ('webapi',),
        }.items():
            for consumer in consumers:
                condition = services[consumer]['depends_on'][job]['condition']
                assert condition == 'service_completed_successfully', (consumer, job, condition)
        assert services['postgres-init']['depends_on']['postgres']['condition'] == 'service_healthy'
        for job, server in [('openbao-bootstrap', 'openbao'), ('rauthy-verify', 'rauthy')]:
            assert services[job]['depends_on'][server]['condition'] == 'service_started'
        for first, second in [('openbao-bootstrap', 'openbao'), ('openfga-migrate', 'openfga'),
                              ('backup-init', 'postgres-init'), ('rauthy-configure', 'rauthy-verify')]:
            assert services[first]['image'] == services[second]['image'], (first, second)
        dockerfile = ROOT / 'AppHost/Full/Infrastructure/PostgresServer/Dockerfile'
        assert f"FROM {services['postgres-init']['image']}" in dockerfile.read_text().splitlines()
        for name in ['postgres', 'backupservice']:
            mounts = {v['target']: v['source'] for v in services[name]['volumes']}
            assert mounts['/var/lib/postgresql'] == 'froststream-postgres-data'
            assert '/backups' in mounts
        assert services['databridge']['environment']['Search__RebuildOnStartup'] == 'false'
        assert any(v['target'] == '/bootstrap' and v['type'] == 'bind' for v in services['openbao-bootstrap']['volumes'])
    assert services['frontend']['healthcheck']['test'][-1].endswith('/readyz')
    if args.base_url:
        if args.edition == 'Lite':
            check_lite(args.base_url.rstrip('/'))
        def get(path):
            with urllib.request.urlopen(args.base_url.rstrip('/')+path, timeout=10) as response:
                assert response.status == 200
                data = response.read()
                return json.loads(data) if response.headers.get_content_type() == 'application/json' else data
        assert get('/readyz') == b'Healthy'
        capabilities = get('/api/system/capabilities')
        assert capabilities['deploymentMode'] == args.edition
        assert capabilities['integrations']['liveChat'] == args.live_chat
        status = get('/api/system/integrations')
        assert status['search'] in ('Ready', 1)
        assert status['liveChatSchema'] in (('Ready', 2) if args.live_chat else ('Disabled', 0))
    print(json.dumps({'edition': args.edition, 'liveChat': args.live_chat, 'services': len(services), 'runtimeProbed': bool(args.base_url), 'passed': True}))


if __name__ == '__main__':
    main()
