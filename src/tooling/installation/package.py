#!/usr/bin/env python3
"""Generate private, fresh-install Compose artifacts; never overwrite an installation."""
import argparse
import os
from pathlib import Path
from installation_env import create_environment
import subprocess
import yaml

ROOT = Path(__file__).resolve().parents[2]
OBSOLETE = {'SINGLE_USER_MODE', 'AUTH_ALLOW_SINGLE_USER_MODE_IN_PRODUCTION'}

def generate(edition, output, live_chat=False, frontend_port=None, rauthy_port=None, **identity):
    output = output.resolve()
    if output.exists():
        raise ValueError('Output already exists; choose a new installation directory.')
    output.mkdir(parents=True, mode=0o700)
    source = output/'.publish-input.env'
    create_environment(edition, source, live_chat, frontend_port, rauthy_port, **identity)
    env = dict(os.environ, FROSTSTREAM_ENV_FILE=str(source), FROSTSTREAM_PROFILE_ENV_OUTPUT=str(output/'.env.private'), FROSTSTREAM_COMPOSE_OUTPUT_KIND='profile')
    # Fail rather than silently ignore an incompatible inherited identity setting.
    for name in OBSOLETE | {'Auth__SingleUserMode', 'Auth__AllowSingleUserModeInProduction'}:
        if edition == 'Full' and name in env:
            raise ValueError(f'{name} is obsolete and forbidden in Full')
    project = 'AppHostLite' if edition == 'Lite' else 'AppHostFull'
    try:
        with (output/'publish.log').open('w') as log:
            subprocess.run(['aspire', 'publish', '--apphost', str(ROOT/'AppHost'/edition/project/f'{project}.csproj'), '-o', str(output), '--non-interactive', '--nologo'], cwd=ROOT, env=env, stdout=log, stderr=subprocess.STDOUT, check=True)
    finally:
        source.unlink(missing_ok=True)
    (output/'.env.private').replace(output/'.env'); (output/'.env').chmod(0o600)
    spec_path = output/'docker-compose.yaml'
    spec = yaml.safe_load(spec_path.read_text())
    for service in spec['services'].values():
        if service.get('build'):
            build = service['build']
            context = ROOT.parent if build['dockerfile'].startswith('src/') else ROOT
            if not (context / build['dockerfile']).is_file():
                raise ValueError(f"Missing published Dockerfile {build['dockerfile']}")
            build['context'] = str(context)
        for volume in service.get('volumes', []):
            if volume.get('type') == 'bind' and volume['source'].startswith('../../'):
                volume['source'] = str(ROOT/volume['source'][6:])
    spec_path.write_text(yaml.safe_dump(spec, sort_keys=False))
    (output/'INSTALLATION').write_text(f'FrostStream {edition}; live chat={live_chat}. Private generated inputs. Preserve volumes and recovery keys.\n')
    return output

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('edition', choices=['Lite', 'Full'])
    parser.add_argument('output', type=Path)
    parser.add_argument('--live-chat', action='store_true')
    parser.add_argument('--frontend-port', type=int)
    parser.add_argument('--rauthy-port', type=int)
    parser.add_argument('--public-origin', help='Full public HTTPS frontend origin')
    parser.add_argument('--authority', help='Canonical HTTPS Rauthy issuer ending in /auth/v1/')
    parser.add_argument('--trusted-proxies', help='Comma-separated proxy CIDRs')
    parser.add_argument('--admin-email', help='Rauthy administrator email')
    parser.add_argument('--operator-email', help='FrostStream operator email')
    parser.add_argument('--groups', help='Additional comma-separated Rauthy groups')
    args = parser.parse_args()
    try:
        print(generate(**vars(args)))
    except (ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f'{error}; inspect the installation publish.log. Existing state was not reset.\n')
