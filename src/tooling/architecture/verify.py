#!/usr/bin/env python3
"""Check project dependencies, edition boundaries and the reviewed API inventory."""
import argparse, json, re, sys
from pathlib import Path
import xml.etree.ElementTree as ET
ROOT = Path(__file__).resolve().parents[2]
SNAPSHOT = ROOT / 'tooling/architecture/dependency-baseline.json'
SKIP = {'bin', 'obj', 'node_modules', '.svelte-kit', '.artifacts', 'data'}
def files(pattern):
    return sorted(p for p in ROOT.rglob(pattern) if not SKIP.intersection(p.relative_to(ROOT).parts))
def inventory():
    graph, runtime_refs, errors = {}, {}, []
    for p in files('*.csproj'):
        doc = ET.parse(p).getroot()
        key = p.relative_to(ROOT).as_posix()
        refs = []
        runtime_refs[key] = []
        for el in doc.iter('ProjectReference'):
            dest = (p.parent / el.attrib['Include'].replace('\\', '/')).resolve()
            if not dest.is_relative_to(ROOT) or not dest.is_file():
                errors.append(f'{p.relative_to(ROOT)}: missing/external reference {el.attrib["Include"]}')
            else:
                ref = dest.relative_to(ROOT).as_posix()
                refs.append(ref)
                if el.attrib.get('ReferenceOutputAssembly') != 'false':
                    runtime_refs[key].append(ref)
        for el in doc.iter('Compile'):
            value = el.attrib.get('Include', '')
            if value and '$' not in value and '@' not in value:
                full = (p.parent / value.replace('\\', '/')).resolve()
                if not full.is_relative_to(ROOT): errors.append(f'{p}: external compile input {value}')
                elif not list(full.parent.glob(full.name)): errors.append(f'{p}: missing compile input {value}')
        output = doc.findtext('.//OutputType')
        graph[key] = {
            'executable': output in ('Exe', 'WinExe') or (output is None and 'Sdk.Web' in doc.attrib.get('Sdk', '')),
            'references': sorted(refs),
            'packages': sorted(e.attrib['Include'] for e in doc.iter('PackageReference')),
        }
    visiting, visited = set(), set()
    def visit(key):
        if key in visiting: errors.append(f'project cycle at {key}'); return
        if key in visited: return
        visiting.add(key)
        for ref in graph[key]['references']: visit(ref)
        visiting.remove(key); visited.add(key)
    if not errors:
        for key in graph: visit(key)
    for key, project in graph.items():
        path = Path(key)
        # Aspire hosts reference runnable services as orchestration metadata.
        # They may still consume shared libraries at runtime.
        if key in {'AppHost/Full/AppHostFull/AppHostFull.csproj', 'AppHost/Lite/AppHostLite/AppHostLite.csproj'}:
            if any(graph[ref]['executable'] for ref in runtime_refs[key]):
                errors.append(f'{key}: AppHost references to executable projects must be metadata only')
            continue
        if path.parts[0] == 'Tests':
            continue
        if key.startswith('Shared/Modules/'):
            if project['executable']: errors.append(f'{key}: reusable module must be a library')
            folder = ROOT / path.parent
            if (folder / 'Program.cs').exists() or list(folder.glob('appsettings*.json')):
                errors.append(f'{key}: module contains host entry point/settings')
        for ref in project['references']:
            if graph[ref]['executable']:
                errors.append(f'{key}: runtime reference to executable {ref}')
        document = ET.parse(ROOT / key).getroot()
        if any('RemoveServiceSettings' in target.attrib.get('Name', '') for target in document.iter('Target')):
            errors.append(f'{key}: appsettings output-removal workaround is forbidden')
    routes=[]
    for p in files('*.cs'):
        if any(part in p.as_posix() for part in ['/Modules/Api/', '/Full/Security/', '/Lite/Infrastructure/Identity/']):
            attrs=re.findall(r'\[(?:Route|HttpGet|HttpPost|HttpPut|HttpPatch|HttpDelete)\([^\n]*',p.read_text(encoding='utf-8-sig'))
            if attrs: routes.append({'source':p.relative_to(ROOT).as_posix(),'attributes':attrs})
    if errors: raise ValueError('\n'.join(errors))
    # Source inventory is rooted at src/, while NuGet's central props file is at
    # the repository root.
    central = ET.parse(ROOT.parent / 'Directory.Packages.props').getroot()
    versions = {el.attrib['Include']:el.attrib['Version'] for el in central.iter('PackageVersion')}
    return {'projects':graph,'centralPackageVersions':versions,'apiRouteAttributes':routes}

FULL_SDK = re.compile(r'^(?:Npgsql(?:\.|$)|NATS\.|Conduit\.NATS|VaultSharp|Typesense|Cleipnir\.Flows\.PostgresSql|FluentMigrator|Microsoft\.AspNetCore\.Authentication\.JwtBearer)', re.I)
PROVIDER_SDK = re.compile(r'^(?:Npgsql(?:\.|$)|NATS\.|Conduit\.NATS|VaultSharp|Typesense|Microsoft\.Data\.Sqlite|Microsoft\.EntityFrameworkCore\.Sqlite|Cleipnir\.Flows\.PostgresSql|FluentMigrator|Lucene\.Net|Microsoft\.AspNetCore\.Authentication\.JwtBearer)', re.I)

def check(graph, root=ROOT, require_restored=False):
    errors = []
    def closure(key):
        result = set()
        def visit(k):
            if k in result: return
            result.add(k)
            for ref in graph[k]['references']: visit(ref)
        visit(key)
        return result
    for key, project in graph.items():
        shared = key.startswith(('Shared/Core/', 'Shared/Contracts/', 'Shared/Persistence/', 'Shared/Modules/'))
        lite = key.startswith('AppHost/Lite/')
        if key.startswith('Tests/') or key in (
                'AppHost/Full/AppHostFull/AppHostFull.csproj', 'AppHost/Lite/AppHostLite/AppHostLite.csproj'):
            continue
        seen = closure(key)
        if shared or lite:
            for dependency in seen:
                if dependency.startswith('AppHost/Full/'):
                    errors.append(f'{key}: forbidden Full dependency {dependency}')
                for package in graph[dependency]['packages']:
                    # Both WebAPI compositions implement the standard browser OIDC protocol.
                    if package == 'Microsoft.AspNetCore.Authentication.OpenIdConnect' and dependency != 'Shared/Modules/Api/WebAPI.csproj':
                        errors.append(f'{key}: browser OIDC belongs to the shared WebAPI')
                    if (PROVIDER_SDK if shared else FULL_SDK).match(package):
                        errors.append(f'{key}: forbidden SDK {package} through {dependency}')
                if 'Conduit.NATS.csproj' in dependency:
                    errors.append(f'{key}: forbidden NATS project {dependency}')
        for ref in project['references']:
            if ref == 'AppHost/Full/Security/Security.csproj' and key != 'AppHost/Full/Hosts/WebAPI/WebAPIHost.csproj':
                errors.append(f'{key}: only the Full WebAPI host may reference Full security')
        for dependency in seen - {key}:
            if shared and dependency.startswith(('AppHost/Lite/', 'AppHost/Full/')):
                errors.append(f'{key}: shared code depends on edition {dependency}')
            if key.startswith('AppHost/Full/') and dependency.startswith('AppHost/Lite/'):
                errors.append(f'{key}: Full depends on Lite {dependency}')
            if key.startswith(('Shared/Core/', 'Shared/Persistence/')) and dependency.startswith('Shared/Modules/'):
                errors.append(f'{key}: lower layer depends on application module {dependency}')
            if dependency == 'AppHost/Full/Security/Security.csproj' and key != 'AppHost/Full/Hosts/WebAPI/WebAPIHost.csproj':
                errors.append(f'{key}: Full security is owned by the WebAPI host')
            if dependency.startswith('Shared/Integrations/Typesense/') and key != 'AppHost/Full/Hosts/DataBridge/DataBridgeHost.csproj':
                errors.append(f'{key}: Typesense is owned by the Full DataBridge host')
        if key.startswith('Shared/Contracts/') and project['references']:
            errors.append(f'{key}: contracts must not reference implementation projects')
        if any(package.startswith('FluentMigrator') for package in project['packages']):
            errors.append(f'{key}: historical migration runner is forbidden')
    # Imports also catch fully qualified vendor calls even without a PackageReference edit.
    imports = re.compile(r'\b(?:using\s+(?:static\s+)?)?(?:Npgsql|NATS\.Client|Conduit\.NATS|VaultSharp|Typesense(?:\.Setup)?|Microsoft\.Data\.Sqlite)(?:\.|;)')
    for folder in ['Shared/Core', 'Shared/Contracts', 'Shared/Persistence', 'Shared/Modules']:
        for source in (root / folder).rglob('*.cs'):
            if {'bin', 'obj'}.intersection(source.parts): continue
            code = re.sub(r'//[^\n]*|/\*.*?\*/', '', source.read_text(), flags=re.S)
            code = re.sub(r'"(?:[^"\\]|\\.)*"', '""', code)
            if imports.search(code): errors.append(f'{source.relative_to(root)}: vendor SDK used in shared code')
            if re.search(r'\b(?:Lucene\.|Typesense\b|ITypesense\w*\b|Typesense\w*\b|SearchParameters\b|FilterBy\b|\w+CollectionSchema\b|FrostStream\.(?:Lite|Full)\.)', code):
                errors.append(f'{source.relative_to(root)}: edition/provider implementation in shared code')
    assets = root / 'AppHost/Lite/Backend/obj/project.assets.json'
    if assets.exists():
        libraries = json.loads(assets.read_text())['libraries']
        if require_restored and not any(name.startswith('Lucene.Net/') for name in libraries):
            errors.append('Lite restored graph: missing Lucene.Net')
        for name in libraries:
            if FULL_SDK.match(name.split('/')[0]) or name.startswith(('FrostStream.Full.', 'FrostStream.Integrations.Typesense/')):
                errors.append(f'Lite restored graph: forbidden dependency {name}')
    elif require_restored: errors.append('Restore AppHost/Lite/Backend before checking its transitive package graph')
    if (root / 'AppHost/Full/Infrastructure/Postgres/Migrations').exists():
        errors.append('Historical PostgreSQL migrations must not be shipped')
    if errors:
        raise ValueError('\n'.join(sorted(set(errors))))
    return {'projects': len(graph), 'boundaries': 'passed', 'lite_provider': 'Lucene', 'full_provider': 'Typesense'}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--capture', action='store_true')
    parser.add_argument('--require-restored', action='store_true')
    args = parser.parse_args()
    data = inventory()
    check(data['projects'], ROOT, args.require_restored)
    if args.capture:
        SNAPSHOT.write_text(json.dumps(data,indent=2)+'\n')
        print(f'Captured {len(data["projects"])} projects and {len(data["apiRouteAttributes"])} API source files.')
    else:
        baseline=json.loads(SNAPSHOT.read_text())
        if data != baseline:
            sys.exit('Source graph/API inventory changed. Review the changes and explicitly recapture the baseline; do not silently accept drift.')
        print('PASS: references contained, compile links valid, no cycles, graph/API baseline unchanged.')
if __name__=='__main__':
    try: main()
    except (ValueError, OSError, ET.ParseError) as e: sys.exit(str(e))
