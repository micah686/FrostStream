#!/usr/bin/env python3
"""Create a private fresh-install env from the copied template; never reset existing state."""
import argparse
from installation_env import create_environment
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
p=argparse.ArgumentParser();p.add_argument('edition',choices=['Lite','Full']);a=p.parse_args()
folder=ROOT/'.artifacts/installations'/a.edition
folder.mkdir(parents=True,exist_ok=True)
output=folder/'fixture.env'
if output.exists():p.error(f'{output} exists; use a new checkout for another clean install')
create_environment(a.edition, output)
(folder/'OWNED_BY_FROSTSTREAM').write_text('Fresh disposable installation; no cleanup of global named volumes is authorized.\n')
print(output)
