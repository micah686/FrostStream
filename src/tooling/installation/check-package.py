#!/usr/bin/env python3
"""Read-only validation of generated fresh-install artifacts and optional runtime probes."""
import argparse
import json
import re
from pathlib import Path
import urllib.request
import yaml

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
legacy = ('authentik', 'akadmin', '/application/o/', '/api/v3/core/')
assert all(old not in graph for old in legacy), 'Obsolete identity provider in Compose'
private = {}
assert ('clickhouse' in services) == args.live_chat
assert all(not item.get('external') and not item.get('name') for item in spec.get('volumes', {}).values()), 'Volumes must be installation/project scoped'
for name in ('.env', 'installation.env'):
    path = args.package / name
    assert path.is_file() and path.stat().st_mode & 0o077 == 0, f'Private {name} permissions required'
    entries = dict(line.split('=', 1) for line in path.read_text().splitlines()
                   if '=' in line and not line.lstrip().startswith('#'))
    private[name] = {k: v.strip("'\"") for k, v in entries.items()}
    assert not any(old in f'{key}={value}'.lower() for key, value in entries.items()
                   for old in legacy), f'Obsolete identity settings in {name}'
    if args.edition == 'Lite':
        assert not any('rauthy' in key.lower() or key in ('ENC_KEYS', 'ENC_KEY_ACTIVE') for key in entries)
    else:
        for key in ('ENC_KEYS', 'RAUTHY_DB_PASSWORD', 'RAUTHY_CLIENT_SECRET', 'RAUTHY_DIRECTORY_API_KEY',
                    'RAUTHY_CLUSTER_API_SECRET', 'RAUTHY_CLUSTER_RAFT_SECRET', 'RAUTHY_VERIFY_API_KEY'):
            assert private[name].get(key), f'Missing {key} in {name}. Restore original settings from escrow.'
if args.edition == 'Lite':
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
    active = services['rauthy-configure']['environment']['ENC_KEY_ACTIVE']
    assert private['installation.env'].get('ENC_KEY_ACTIVE') == active, 'Restore the original ENC_KEY_ACTIVE'
    assert private['.env']['ENC_KEYS'] == private['installation.env']['ENC_KEYS'], 'Mismatched ENC_KEYS in private settings'
    assert private['.env']['ENC_KEYS'].startswith(active + '/'), 'Missing active encryption key'
    assert re.fullmatch(r'ghcr.io/sebadob/rauthy(?::[^@]+)?@sha256:[0-9a-f]{64}', services['rauthy']['image'])
    assert services['rauthy-configure']['environment']['ENC_KEYS'] == '${ENC_KEYS}'
    web = services['webapi']['environment']
    assert web['Auth__ClientSecret'] == '${RAUTHY_CLIENT_SECRET}'
    assert web['Rauthy__DirectoryApiKey'] == '${RAUTHY_DIRECTORY_API_KEY}'
    assert not any(secret in json.dumps(web) for secret in
                   ('ENC_KEYS', 'RAUTHY_ADMIN_PASSWORD', 'RAUTHY_DB_PASSWORD', 'RAUTHY_PROVISION_API_KEY', 'RAUTHY_VERIFY_API_KEY'))
    assert services['webapi']['depends_on']['rauthy-verify']['condition'] == 'service_completed_successfully'
    for name in ['postgres', 'backupservice']:
        mounts = {v['target']: v['source'] for v in services[name]['volumes']}
        assert mounts['/var/lib/postgresql'] == 'froststream-postgres-data'
        assert '/backups' in mounts
    assert services['databridge']['environment']['Search__RebuildOnStartup'] == 'false'
    assert any(v['target'] == '/bootstrap' and v['type'] == 'bind' for v in services['openbao-bootstrap']['volumes'])
assert services['frontend']['healthcheck']['test'][-1].endswith('/readyz')
if args.base_url:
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
