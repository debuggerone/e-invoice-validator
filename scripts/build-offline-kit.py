#!/usr/bin/env python3
"""Combine a verified portable distribution with operator-supplied offline assets.

The operator must independently authenticate the input digest and establish redistribution rights.
This local kit is not a release, signature or license approval.
"""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import stat
import tempfile
import unicodedata
import zipfile

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('distribution', type=Path, help='Directory containing the verified ERP distribution and SHA256SUMS')
parser.add_argument('rid', choices=['linux-x64', 'win-x64'])
parser.add_argument('assets', type=Path, help='Operator-supplied offline asset ZIP')
parser.add_argument('asset_sha256', help='Independently authenticated asset ZIP SHA-256')
parser.add_argument('output', type=Path, help='New ZIP below project-local var/')
parser.add_argument('--version', required=True)
parser.add_argument('--source-commit', required=True)
parser.add_argument('--runtime-profile', help='Declared offline runtime profile to check before including the bundle')
parser.add_argument('--require', action='append', default=[], choices=['xml', 'pdf', 'existing-pdf', 'embed-pdf', 'compare-pdf', 'extract-pdf', 'render-pdf'],
                    help='Require the profile assets needed by an offline operation; repeat for multiple operations')
args = parser.parse_args()
if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?', args.version) or not re.fullmatch(r'[0-9a-f]{40}', args.source_commit):
    raise SystemExit('A valid version and lowercase source commit are required')
if not re.fullmatch(r'[0-9A-Fa-f]{64}', args.asset_sha256):
    raise SystemExit('An independently authenticated asset ZIP digest is required')
if args.require and not args.runtime_profile:
    raise SystemExit('--require needs --runtime-profile')
output = args.output.resolve()
if not output.is_relative_to((ROOT / 'var').resolve()) or output.exists():
    raise SystemExit('Output must be a new file below project-local var/')
if args.assets.is_symlink() or not args.assets.is_file():
    raise SystemExit('Asset ZIP must be a regular file')
verifier_spec = importlib.util.spec_from_file_location('erp_distribution_verifier', ROOT / 'scripts/verify-erp-distribution.py')
verifier = importlib.util.module_from_spec(verifier_spec)
verifier_spec.loader.exec_module(verifier)
verifier.verify(args.distribution, args.rid, args.version, args.source_commit)

def verify_assets(archive_path):
    def pairs(items):
        result = {}
        for key, value in items:
            if key in result: raise ValueError('Duplicate offline inventory property')
            result[key] = value
        return result
    def safe(name):
        if not isinstance(name, str) or not name or len(name) > 1024 or name.startswith('/') or any(c in name for c in '\\:<>"|?*') or any(unicodedata.category(c) == 'Cc' for c in name):
            raise ValueError('Unsafe offline asset path')
        for part in name.split('/'):
            if part in ('', '.', '..') or part.endswith(('.', ' ')) or re.match(r'^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)', part, re.I):
                raise ValueError('Unsafe offline asset path')
    with zipfile.ZipFile(archive_path) as archive:
        entries = archive.infolist()
        if not entries or len(entries) > 5001: raise ValueError('Invalid offline archive entry count')
        index = {}
        for entry in entries:
            name = entry.filename[:-1] if entry.is_dir() else entry.filename
            safe(name)
            mode = (entry.external_attr >> 16) & 0xF000
            if mode not in (0, stat.S_IFREG, stat.S_IFDIR) or entry.is_dir() and mode == stat.S_IFREG or not entry.is_dir() and mode == stat.S_IFDIR:
                raise ValueError('Links and special offline entries are not accepted')
            if not entry.is_dir():
                if name.lower() in index: raise ValueError('Duplicate offline asset path')
                index[name.lower()] = entry
        descriptor = index.get('offline-assets.json')
        if descriptor is None or descriptor.file_size > 1_000_000: raise ValueError('Offline asset inventory is missing or oversized')
        with archive.open(descriptor) as stream:
            raw = stream.read(1_000_001)
        if len(raw) > 1_000_000: raise ValueError('Offline inventory exceeds its byte limit')
        manifest = json.loads(raw, object_pairs_hook=pairs)
        if not isinstance(manifest, dict) or set(manifest) != {'schemaVersion', 'files', 'rulePackages'} or type(manifest['schemaVersion']) is not int or manifest['schemaVersion'] != 1 or not isinstance(manifest['files'], list) or not 1 <= len(manifest['files']) <= 5000 or not isinstance(manifest['rulePackages'], list) or len(manifest['rulePackages']) > 32:
            raise ValueError('Invalid offline inventory')
        files = {}
        for item in manifest['files']:
            if not isinstance(item, dict) or not {'path', 'sha256', 'kind'} <= item.keys() or set(item) - {'path', 'sha256', 'kind', 'license', 'notice', 'executable'}:
                raise ValueError('Invalid offline asset entry')
            name = item['path']; safe(name)
            executable = item.get('executable', False)
            if name.startswith('.') or name.lower() == 'offline-assets.json' or name.lower() in files or item['kind'] not in ('rule', 'tool', 'data', 'notice') or not isinstance(item['sha256'], str) or not re.fullmatch(r'[0-9A-Fa-f]{64}', item['sha256']) or not isinstance(executable, bool) or executable and item['kind'] != 'tool':
                raise ValueError('Invalid or duplicate offline asset entry')
            if item['kind'] != 'notice' and (not isinstance(item.get('license'), str) or not item['license'].strip() or len(item['license']) > 256 or not isinstance(item.get('notice'), str) or not item['notice'].strip()):
                raise ValueError('Offline asset license or notice is missing')
            files[name.lower()] = item
        if set(index) != set(files) | {'offline-assets.json'}: raise ValueError('Offline inventory does not match archive')
        total = 0
        for name, item in files.items():
            if item['kind'] != 'notice' and (item['notice'].lower() not in files or files[item['notice'].lower()]['kind'] != 'notice'):
                raise ValueError('Offline license notice is not included')
            entry = index[name]
            if entry.file_size > 256_000_000 or entry.file_size > 1_000_000_000 - total or item['kind'] == 'notice' and not 1 <= entry.file_size <= 1_000_000:
                raise ValueError('Offline asset exceeds its size limit')
            digest = hashlib.sha256(); size = 0
            with archive.open(entry) as stream:
                while chunk := stream.read(65536):
                    size += len(chunk)
                    if size > entry.file_size: raise ValueError('Offline asset exceeds its declared length')
                    digest.update(chunk)
            if size != entry.file_size or digest.hexdigest() != item['sha256'].lower(): raise ValueError('Offline asset digest mismatch')
            total += size
        packages = set()
        for package in manifest['rulePackages']:
            safe(package)
            name = package.lower()
            if name in packages or name + '/manifest.json' not in files or files[name + '/manifest.json']['kind'] != 'rule':
                raise ValueError('Offline rule package registration is invalid')
            packages.add(name)
        if args.runtime_profile:
            safe(args.runtime_profile)
            profile_name = args.runtime_profile.lower()
            if profile_name not in files or files[profile_name]['kind'] != 'data':
                raise ValueError('Runtime profile must be a declared data asset')
            profile_entry = index[profile_name]
            if profile_entry.file_size > 1_000_000:
                raise ValueError('Runtime profile exceeds its byte limit')
            with archive.open(profile_entry) as stream:
                profile = json.loads(stream.read(1_000_001), object_pairs_hook=pairs)
            allowed = {'schemaVersion', 'rulePackage', 'ruleVersion', 'qpdf', 'veraPdf', 'ghostscript', 'pdfText', 'icc', 'font', 'java'}
            if not isinstance(profile, dict) or set(profile) - allowed or not {'schemaVersion', 'rulePackage', 'ruleVersion'} <= profile.keys() or type(profile['schemaVersion']) is not int or profile['schemaVersion'] != 1:
                raise ValueError('Invalid offline runtime profile')
            safe(profile['rulePackage'])
            if profile['rulePackage'].lower() not in packages or not isinstance(profile['ruleVersion'], str) or not profile['ruleVersion'].strip() or len(profile['ruleVersion']) > 256:
                raise ValueError('Invalid runtime rule package or version')
            rule_file = index[profile['rulePackage'].lower() + '/manifest.json']
            if rule_file.file_size > 1_000_000:
                raise ValueError('Runtime rule manifest exceeds its byte limit')
            with archive.open(rule_file) as stream:
                rule_manifest = json.loads(stream.read(1_000_001), object_pairs_hook=pairs)
            if not isinstance(rule_manifest, dict) or rule_manifest.get('version') != profile['ruleVersion']:
                raise ValueError('Runtime rule version does not match the package manifest')
            for role in ('qpdf', 'veraPdf', 'ghostscript', 'pdfText', 'icc', 'font', 'java'):
                path = profile.get(role)
                if path is None:
                    continue
                safe(path)
                item = files.get(path.lower())
                expected_kind = 'data' if role in ('icc', 'font') else 'tool'
                if item is None or item['kind'] != expected_kind or expected_kind == 'tool' and not item.get('executable', False):
                    raise ValueError('Runtime profile references a missing or incompatible ' + role + ' asset')
                if role == 'java':
                    parts = path.split('/')
                    java_name = 'java.exe' if args.rid == 'win-x64' else 'java'
                    if len(parts) < 2 or parts[-2].lower() != 'bin' or parts[-1].lower() != java_name:
                        raise ValueError('Java must identify the target runtime bin/' + java_name)
            operations = {
                'xml': (), 'pdf': ('qpdf', 'veraPdf', 'icc', 'font'),
                'existing-pdf': ('qpdf', 'veraPdf', 'ghostscript', 'pdfText', 'icc'),
                'embed-pdf': ('qpdf', 'veraPdf'), 'compare-pdf': ('qpdf', 'veraPdf', 'pdfText'),
                'extract-pdf': ('qpdf', 'veraPdf'), 'render-pdf': ('qpdf', 'veraPdf')
            }
            for operation in args.require:
                missing = [role for role in operations[operation] if profile.get(role) is None]
                if missing:
                    raise ValueError('Runtime profile lacks assets for ' + operation + ': ' + ', '.join(missing))

portable_name = 'einvoice-erp-' + args.rid + '.zip'
selected = [portable_name] + (['einvoice-cli-setup-win-x64.exe'] if args.rid == 'win-x64' else [])
checksums = verifier.manifest((args.distribution / 'SHA256SUMS').read_bytes())
output.parent.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix='offline-kit-', dir=output.parent) as scratch_name:
    scratch = Path(scratch_name)
    def snapshot(source, name, expected, maximum):
        target = scratch / name
        digest = hashlib.sha256()
        size = 0
        with source.open('rb') as incoming, target.open('xb') as outgoing:
            while chunk := incoming.read(65536):
                size += len(chunk)
                if size > maximum: raise ValueError('Kit input exceeds the byte limit')
                digest.update(chunk)
                outgoing.write(chunk)
        if digest.hexdigest() != expected.lower(): raise ValueError('Kit input digest changed or did not match')
        return target
    staged = [snapshot(args.distribution / name, name, checksums[name], 2_000_000_000) for name in selected]
    (scratch / 'SHA256SUMS').write_text(''.join(checksums[name] + '  ' + name + '\n' for name in selected), encoding='ascii')
    verifier.verify(scratch, args.rid, args.version, args.source_commit)
    asset_zip = snapshot(args.assets, 'offline-assets.zip', args.asset_sha256, 1_000_000_000)
    verify_assets(asset_zip)
    instructions = (
        'This kit contains a portable CLI distribution and an operator-supplied offline asset bundle. The kit itself is unsigned.\n'
        'Verify release provenance and the independently authenticated asset digest before use.\n'
        'Extract the portable CLI ZIP. Create a private existing parent directory for assets.\n'
        'Run: einvoice provision-offline ABSOLUTE_PATH_TO_offline-assets.zip ' + args.asset_sha256.lower() + ' ABSOLUTE_NEW_ASSET_DIRECTORY\n'
        'Installation verifies the full asset inventory; a digest or this kit does not grant redistribution rights.\n'
        'See docs/erp-distribution.md in the portable CLI for runtime profile and platform instructions.\n'
    ).encode('utf-8')
    if args.runtime_profile:
        instructions += ('Checked runtime profile: ' + args.runtime_profile + '\n' +
                         'Checked operation asset declarations: ' + (', '.join(sorted(set(args.require))) if args.require else 'none') + '\n' +
                         'Run the offline wrapper with this profile after installation; independently verify tools, rules and licenses.\n').encode('utf-8')
    (scratch / 'INSTALL-OFFLINE.txt').write_bytes(instructions)
    staged += [asset_zip, scratch / 'INSTALL-OFFLINE.txt']
    inventory = []
    for file in staged:
        with file.open('rb') as stream:
            inventory.append(hashlib.file_digest(stream, 'sha256').hexdigest() + '  ' + file.name)
    (scratch / 'SHA256SUMS').write_text('\n'.join(inventory) + '\n', encoding='ascii')
    staged.append(scratch / 'SHA256SUMS')
    created = False
    try:
        with output.open('xb') as destination:
            created = True
            with zipfile.ZipFile(destination, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as kit:
                for file in staged: kit.write(file, file.name)
    except Exception:
        if created: output.unlink(missing_ok=True)
        raise
with output.open('rb') as stream:
    print(hashlib.file_digest(stream, 'sha256').hexdigest() + '  ' + output.name)
