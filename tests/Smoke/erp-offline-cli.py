#!/usr/bin/env python3
"""Exercise local-only CLI provisioning with synthetic assets."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

if len(sys.argv) != 2:
    raise SystemExit('Usage: erp-offline-cli.py <absolute-cli.dll>')
root = Path(__file__).resolve().parents[2]
scratch_root = root / 'var/ci/tmp'
scratch_root.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix='erp-offline-', dir=scratch_root) as temporary:
    scratch = Path(temporary)
    if os.name != 'nt': scratch.chmod(0o700)
    files = {'tools/example': b'synthetic executable', 'licenses/example.txt': b'synthetic license notice'}
    sha = lambda data: hashlib.sha256(data).hexdigest()
    inventory = {'schemaVersion': 1, 'files': [
        {'path': 'tools/example', 'sha256': sha(files['tools/example']), 'kind': 'tool', 'license': 'synthetic', 'notice': 'licenses/example.txt', 'executable': True},
        {'path': 'licenses/example.txt', 'sha256': sha(files['licenses/example.txt']), 'kind': 'notice'}], 'rulePackages': []}
    source = scratch / 'source'
    for name, value in files.items():
        asset = source / name
        asset.parent.mkdir(parents=True, exist_ok=True)
        asset.write_bytes(value)
    manifest = scratch / 'manifest.json'
    manifest.write_text(json.dumps(inventory), encoding='utf-8')
    archive = scratch / 'bundle.zip'
    build = subprocess.run([sys.executable, str(root / 'scripts/build-offline-assets.py'), str(source), str(manifest), str(archive)],
                           stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=45, check=False)
    if build.returncode != 0 or not archive.is_file():
        raise SystemExit('Offline bundle construction failed: ' + build.stderr.decode('utf-8', 'replace'))
    digest = sha(archive.read_bytes())
    installed = scratch / 'installed'
    result = subprocess.run(['dotnet', sys.argv[1], 'provision-offline', str(archive), digest, str(installed)],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=45, check=False)
    if result.returncode != 0 or json.loads(result.stdout)['fileCount'] != 2 or (installed / 'tools/example').read_bytes() != files['tools/example']:
        raise SystemExit('Offline CLI installation failed: ' + result.stderr.decode('utf-8', 'replace'))
    failed = scratch / 'failed'
    result = subprocess.run(['dotnet', sys.argv[1], 'provision-offline', str(archive), '0' * 64, str(failed)],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=45, check=False)
    if result.returncode != 3 or failed.exists():
        raise SystemExit('Offline CLI accepted a wrong archive digest')
    inventory['files'][0]['notice'] = 'licenses/missing.txt'
    manifest.write_text(json.dumps(inventory), encoding='utf-8')
    rejected_archive = scratch / 'unlicensed.zip'
    build = subprocess.run([sys.executable, str(root / 'scripts/build-offline-assets.py'), str(source), str(manifest), str(rejected_archive)],
                           stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=45, check=False)
    if build.returncode == 0 or rejected_archive.exists():
        raise SystemExit('Offline bundle builder accepted a missing license notice')
print('Offline CLI provisioning verified using synthetic assets.')
