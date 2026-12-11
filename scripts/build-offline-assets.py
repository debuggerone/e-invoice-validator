#!/usr/bin/env python3
"""Assemble locally obtained, license-reviewed assets into an offline installation bundle."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import zipfile

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('source', type=Path, help='Private directory containing locally provisioned assets')
parser.add_argument('manifest', type=Path, help='Operator-reviewed offline-assets-v1 manifest')
parser.add_argument('output', type=Path, help='New ZIP under this project var/ directory')
args = parser.parse_args()
source = args.source.resolve()
output = args.output.resolve()
if not source.is_dir() or args.source.is_symlink() or not output.is_relative_to((root / 'var').resolve()) or output.exists():
    raise SystemExit('Expected a source directory and a new output under project var/')
raw = args.manifest.read_bytes()
if len(raw) > 1_000_000:
    raise SystemExit('Manifest exceeds the byte limit')
def unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result: raise ValueError('Duplicate manifest property')
        result[key] = value
    return result
manifest = json.loads(raw, object_pairs_hook=unique)
if set(manifest) != {'schemaVersion', 'files', 'rulePackages'} or manifest['schemaVersion'] != 1 or not isinstance(manifest['files'], list) or not 1 <= len(manifest['files']) <= 5000 or not isinstance(manifest['rulePackages'], list) or len(manifest['rulePackages']) > 32:
    raise SystemExit('Invalid manifest')
def safe(value):
    if not isinstance(value, str) or not value or len(value) > 1024 or value.startswith('.') or any(c in value for c in '\\:<>"|?*') or any(ord(c) < 32 for c in value):
        raise ValueError('Unsafe asset path')
    parts = value.split('/')
    if any(part in ('', '.', '..') or part.endswith(('.', ' ')) or re.match(r'^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)', part, re.I) for part in parts):
        raise ValueError('Unsafe asset path')
    return PurePosixPath(value)
files = {}
total = 0
for item in manifest['files']:
    if not isinstance(item, dict) or not {'path', 'sha256', 'kind'} <= item.keys() or set(item) - {'path', 'sha256', 'kind', 'license', 'notice', 'executable'}:
        raise ValueError('Invalid asset entry')
    name = item['path']
    safe(name)
    if name.lower() == 'offline-assets.json' or name.lower() in files or item['kind'] not in ('rule', 'tool', 'data', 'notice') or not isinstance(item['sha256'], str) or not re.fullmatch('[a-fA-F0-9]{64}', item['sha256']) or not isinstance(item.get('executable', False), bool) or item.get('executable', False) and item['kind'] != 'tool':
        raise ValueError('Invalid or duplicate asset entry')
    path = source
    for part in name.split('/'):
        path = path / part
        if path.is_symlink(): raise ValueError('Linked assets are not allowed')
    if not path.is_file() or path.stat().st_size > 256_000_000:
        raise ValueError('Missing or oversized asset')
    total += path.stat().st_size
    if total > 1_000_000_000: raise ValueError('Assets exceed the total byte limit')
    with path.open('rb') as stream:
        if hashlib.file_digest(stream, 'sha256').hexdigest() != item['sha256'].lower(): raise ValueError('Asset hash mismatch')
    files[name.lower()] = (item, path)
for item, path in files.values():
    if item['kind'] == 'notice':
        if not 1 <= path.stat().st_size <= 1_000_000: raise ValueError('Notice must be nonempty and bounded')
    elif not isinstance(item.get('license'), str) or not item['license'].strip() or len(item['license']) > 256 or not isinstance(item.get('notice'), str) or item['notice'].lower() not in files or files[item['notice'].lower()][0]['kind'] != 'notice':
        raise ValueError('Asset license or notice is missing')
packages = set()
for package in manifest['rulePackages']:
    safe(package)
    if package.lower() in packages or (package + '/manifest.json').lower() not in files or files[(package + '/manifest.json').lower()][0]['kind'] != 'rule':
        raise ValueError('Rule package manifest is missing')
    packages.add(package.lower())
output.parent.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(output, 'x', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
    archive.writestr('offline-assets.json', raw)
    for item, path in files.values():
        archive.write(path, item['path'])
with output.open('rb') as stream:
    print(hashlib.file_digest(stream, 'sha256').hexdigest() + '  ' + output.name)
