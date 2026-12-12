#!/usr/bin/env python3
"""Build a local self-contained ERP CLI staging directory and portable zip.

This is a packaging input for the existing release gates, not a release or signing tool.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VAR = (ROOT / 'var').resolve()
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('rid', choices=['linux-x64', 'win-x64', 'win-x86'])
parser.add_argument('output', type=Path, help='New directory beneath project-local var/')
parser.add_argument('--sbom', type=Path, required=True, help='Reviewed CycloneDX dependency inventory')
parser.add_argument('--version', required=True, help='Version selected for the integrated validation batch')
parser.add_argument('--source-commit', required=True, help='Exact source commit used to build the distribution')
parser.add_argument('--native-frontend', type=Path, help='Previously built NativeAOT validation frontend')
args = parser.parse_args()
if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?', args.version) or not re.fullmatch(r'[0-9a-f]{40}', args.source_commit):
    raise SystemExit('An explicit version and lowercase 40-character source commit are required')
output = args.output.resolve()
if not output.is_relative_to(VAR) or output == VAR or output.exists():
    raise SystemExit('Output must be a new directory beneath project-local var/')
sbom = args.sbom.resolve()
if not sbom.is_relative_to(VAR) or not sbom.is_file() or sbom.stat().st_size > 20_000_000:
    raise SystemExit('A bounded reviewed SBOM under project-local var/ is required')
if json.loads(sbom.read_text(encoding='utf-8')).get('bomFormat') != 'CycloneDX':
    raise SystemExit('Expected a CycloneDX SBOM')
dotnet = shutil.which('dotnet')
if not dotnet:
    raise SystemExit('The build host requires the .NET SDK')
dotnet_root = Path(os.environ.get('DOTNET_ROOT') or Path(dotnet).resolve().parent).resolve()
notices = [dotnet_root / 'LICENSE.txt', dotnet_root / 'ThirdPartyNotices.txt']
if any(not notice.is_file() for notice in notices):
    raise SystemExit('The .NET runtime license and notices are required')
output.mkdir(parents=True)
stage = output / 'portable'
stage.mkdir()
def run(*command):
    subprocess.run(command, cwd=ROOT, check=True)

def project_locks():
    return {path: path.read_bytes() for path in (ROOT / 'src').rglob('packages*.lock.json')}

def checked_runtime_restore(project):
    # RID-specific targets are not present in the framework-only repository locks.
    # Resolve them temporarily, but accept only packages and hashes already reviewed
    # by the repository lockfiles and retain every existing framework dependency.
    before = project_locks()
    reviewed = set()
    for data in before.values():
        for dependencies in json.loads(data)['dependencies'].values():
            for name, item in dependencies.items():
                if 'resolved' in item and 'contentHash' in item:
                    reviewed.add((name.lower(), item['resolved'].lower(), item['contentHash']))
    try:
        project_path = ROOT / 'src' / project / (project + '.csproj')
        run(dotnet, 'restore', str(project_path), '--runtime', args.rid, '--use-lock-file', '--force-evaluate')
        after = project_locks()
        for path, data in before.items():
            if path not in after:
                raise RuntimeError('Runtime restore removed a reviewed lockfile.')
            previous = json.loads(data)['dependencies']
            current = json.loads(after[path])['dependencies']
            for target, dependencies in previous.items():
                if current.get(target) != dependencies:
                    raise RuntimeError(f'Runtime restore changed reviewed framework dependencies: {path} target {target}; before={dependencies!r}; after={current.get(target)!r}')
        for path, data in after.items():
            previous = json.loads(before[path])['dependencies'] if path in before else {}
            for target, dependencies in json.loads(data)['dependencies'].items():
                if target in previous:
                    continue
                for name, item in dependencies.items():
                    if 'resolved' in item and 'contentHash' in item and (name.lower(), item['resolved'].lower(), item['contentHash']) not in reviewed:
                        raise RuntimeError('Runtime restore introduced an unreviewed package: ' + name)
        return before
    except BaseException:
        for path in project_locks().keys() - before.keys():
            path.unlink()
        for path, data in before.items():
            path.write_bytes(data)
        raise

def publish(project, directory):
    before = checked_runtime_restore(project)
    try:
        run(dotnet, 'publish', str(ROOT / 'src' / project / (project + '.csproj')), '-c', 'Release',
            '-r', args.rid, '--self-contained', 'true', '--no-restore', '-p:PublishTrimmed=false', '-p:RestoreLockedMode=true',
            '-p:Version=' + args.version, '-p:SourceRevisionId=' + args.source_commit, '-o', str(stage / directory))
    finally:
        for path in project_locks().keys() - before.keys():
            path.unlink()
        for path, data in before.items():
            path.write_bytes(data)
publish('EInvoice.Cli', 'cli')
publish('EInvoice.Api', 'api')
publish('EInvoice.Validation.Worker', 'worker')
if args.rid.startswith('win-'):
    publish('EInvoice.Hybrid.Limiter', 'hybrid-limiter')
if args.native_frontend:
    native = args.native_frontend.resolve()
    if not native.is_relative_to(VAR) or not native.is_file() or native.is_symlink():
        raise SystemExit('Native frontend must be a regular file under project-local var/')
    expected = 'einvoice-native.exe' if args.rid.startswith('win-') else 'einvoice-native'
    if native.name != expected:
        raise SystemExit('Unexpected NativeAOT frontend name')
    (stage / 'native').mkdir()
    shutil.copy2(native, stage / 'native' / native.name)
run(sys.executable, str(ROOT / 'scripts/inventory-nuget-licenses.py'), '--publish', str(stage / 'cli'),
    '--publish', str(stage / 'api'), '--publish', str(stage / 'worker'), *(['--publish', str(stage / 'hybrid-limiter')] if args.rid.startswith('win-') else []),
    '--notices', str(stage / 'licenses' / 'dependencies'))
inventory = json.loads((stage / 'licenses/dependencies/dependency-license-inventory.json').read_text(encoding='utf-8'))
components = json.loads(sbom.read_text(encoding='utf-8')).get('components', [])
sbom_packages = {(item.get('name', '').lower(), item.get('version', '').lower()) for item in components if isinstance(item, dict)}
for identity in inventory['packages']:
    name, version = identity.rsplit('/', 1)
    if (name.lower(), version.lower()) not in sbom_packages:
        raise SystemExit('SBOM does not cover published dependency: ' + identity)
(stage / 'licenses' / 'dotnet').mkdir(parents=True)
for notice in notices:
    shutil.copyfile(notice, stage / 'licenses' / 'dotnet' / notice.name)
for file in ('LICENSE', 'NOTICE', 'COMMERCIAL-LICENSING.md'):
    shutil.copyfile(ROOT / file, stage / file)
(stage / 'docs').mkdir()
for file in ('erp-json-integration.md', 'erp-distribution.md', 'invoice-html-rendering.md', 'hybrid-pdf-dependencies.md', 'native-aot.md', 'licensing.md', 'release.md', 'openapi-erp-v1.yaml'):
    shutil.copyfile(ROOT / 'docs' / file, stage / 'docs' / file)
(stage / 'schemas').mkdir()
for schema in (ROOT / 'schemas').glob('*.schema.json'):
    shutil.copyfile(schema, stage / 'schemas' / schema.name)
shutil.copyfile(sbom, stage / 'dependency-sbom.cdx.json')
(stage / 'distribution.json').write_text(json.dumps({'schemaVersion': 1, 'version': args.version, 'sourceCommit': args.source_commit, 'rid': args.rid}, indent=2) + '\n', encoding='utf-8')
if args.rid.startswith('win-'):
    (stage / 'einvoice.cmd').write_bytes(b'@echo off\r\nif not defined EINVOICE_HYBRID_LIMITER set "EINVOICE_HYBRID_LIMITER=%~dp0hybrid-limiter\\EInvoice.Hybrid.Limiter.exe"\r\n"%~dp0cli\\EInvoice.Cli.exe" %*\r\nexit /b %errorlevel%\r\n')
    (stage / 'einvoice-server.cmd').write_text(
        '@echo off\n'
        'if not defined EINVOICE_VALIDATION_WORKER set "EINVOICE_VALIDATION_WORKER=%~dp0worker\\EInvoice.Validation.Worker.exe"\n'
        'if not defined ASPNETCORE_URLS set "ASPNETCORE_URLS=http://127.0.0.1:8080"\n'
        'if not defined EINVOICE_API_KEY echo Set EINVOICE_API_KEY before starting EInvoice. & if not defined EINVOICE_API_KEY exit /b 1\n'
        'if not defined EINVOICE_RULE_PACKAGE_PATH echo Set EINVOICE_RULE_PACKAGE_PATH before starting EInvoice. & if not defined EINVOICE_RULE_PACKAGE_PATH exit /b 1\n'
        'if not defined EINVOICE_RULE_VERSION echo Set EINVOICE_RULE_VERSION before starting EInvoice. & if not defined EINVOICE_RULE_VERSION exit /b 1\n'
        'pushd "%~dp0api"\n'
        '"%~dp0api\\EInvoice.Api.exe"\n'
        'popd\n', encoding='utf-8', newline='\r\n')

else:
    launcher = stage / 'einvoice'
    launcher.write_text('#!/bin/sh\nset -eu\nroot=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)\nexec "$root/cli/EInvoice.Cli" "$@"\n', encoding='utf-8')
    launcher.chmod(0o755)
    server = stage / 'einvoice-server'
    server.write_text('#!/bin/sh\nset -eu\nroot=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)\n: "${EINVOICE_API_KEY:?Set EINVOICE_API_KEY}" "${EINVOICE_RULE_PACKAGE_PATH:?Set EINVOICE_RULE_PACKAGE_PATH}" "${EINVOICE_RULE_VERSION:?Set EINVOICE_RULE_VERSION}"\nexport EINVOICE_VALIDATION_WORKER="${EINVOICE_VALIDATION_WORKER:-$root/worker/EInvoice.Validation.Worker}"\nexport ASPNETCORE_URLS="${ASPNETCORE_URLS:-http://127.0.0.1:8080}"\ncd "$root/api"\nexec "$root/api/EInvoice.Api"\n', encoding='utf-8')
    server.chmod(0o755)
files = []
for path in sorted(stage.rglob('*')):
    if path.is_symlink():
        raise SystemExit('Linked distribution files are not permitted')
    if path.is_file(): files.append(path)
if len(files) > 20_000 or sum(p.stat().st_size for p in files) > 2_000_000_000:
    raise SystemExit('Distribution exceeds packaging limits')
manifest = []
for path in files:
    with path.open('rb') as stream:
        manifest.append(hashlib.file_digest(stream, 'sha256').hexdigest() + '  ' + path.relative_to(stage).as_posix())
(stage / 'SHA256SUMS').write_text('\n'.join(manifest) + '\n', encoding='ascii')
archive = output / ('einvoice-erp-' + args.rid + '.zip')
with zipfile.ZipFile(archive, 'x', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as target:
    for path in sorted(stage.rglob('*')):
        if path.is_file(): target.write(path, path.relative_to(stage).as_posix())
with archive.open('rb') as stream:
    digest = hashlib.file_digest(stream, 'sha256').hexdigest()
(output / 'SHA256SUMS').write_text(digest + '  ' + archive.name + '\n', encoding='ascii')
print('Prepared unsigned local distribution:', archive)
