#!/usr/bin/env python3
"""Compile an authenticated portable rule profile into an operator-approved browser bundle."""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('package', type=Path)
parser.add_argument('profile')
parser.add_argument('trusted_manifest_sha256')
parser.add_argument('schema_descriptor_sha256')
parser.add_argument('output', type=Path)
args = parser.parse_args()
for digest in (args.trusted_manifest_sha256, args.schema_descriptor_sha256):
    if len(digest) != 64 or any(c not in '0123456789abcdefABCDEF' for c in digest):
        raise SystemExit('Expected SHA-256 digests.')
package = args.package.resolve(strict=True)
manifest_bytes = (package / 'manifest.json').read_bytes()
manifest_hash = hashlib.sha256(manifest_bytes).hexdigest()
if manifest_hash != args.trusted_manifest_sha256.lower() or len(manifest_bytes) > 4_000_000:
    raise SystemExit('Untrusted or oversized rule manifest.')
manifest = json.loads(manifest_bytes)
if manifest.get('schemaVersion') != 1 or args.profile not in manifest.get('profiles', {}):
    raise SystemExit('Unsupported rule package or profile.')
profile = manifest['profiles'][args.profile]
if profile.get('processIdentifiers') is not None and not profile['processIdentifiers']:
    raise SystemExit('An explicitly empty process list is not supported.')
syntax = {'UblInvoice': ('Invoice', 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2'),
          'UblCreditNote': ('CreditNote', 'urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2'),
          'CrossIndustryInvoice': ('CrossIndustryInvoice', 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100')}.get(profile.get('syntax'))
if not syntax or not profile.get('documentIdentifiers'):
    raise SystemExit('Unsupported profile syntax or missing document identity.')
var = (ROOT / 'var').resolve()
output = args.output.resolve()
if not output.is_relative_to(var) or output == var or output.exists():
    raise SystemExit('Output must be a new directory inside project-local var/.')
assets = manifest.get('artifacts', {})
if not isinstance(assets, dict) or len(assets) > 1000:
    raise SystemExit('Invalid asset inventory.')
for asset in assets.values():
    path = PurePosixPath(asset['path'])
    if path.is_absolute() or any(part in ('', '.', '..') for part in path.parts) or '\\' in str(path):
        raise SystemExit('Invalid asset path.')
    source = package.joinpath(*path.parts)
    if source.is_symlink() or not source.resolve(strict=True).is_relative_to(package) or not source.is_file() or source.stat().st_size > 16_000_000:
        raise SystemExit('Invalid rule asset.')
    if hashlib.sha256(source.read_bytes()).hexdigest().lower() != asset['sha256'].lower():
        raise SystemExit('Rule asset hash mismatch.')
steps = [step for step in profile.get('steps', []) if step.get('type') == 'xslt']
if not steps or len(steps) > 20 or any(step.get('resultFormat') != 'svrl' for step in steps):
    raise SystemExit('The profile must have ordered SVRL rule steps.')
compiler = ROOT / 'web/offline-validation/node_modules/.bin/xslt3'
if not compiler.is_file():
    raise SystemExit('Install the browser tooling with npm ci --ignore-scripts first.')
output.parent.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix='.browser-rules-', dir=output.parent) as temp:
    bundle = Path(temp) / 'bundle'
    bundle.mkdir()
    styles = []
    for index, step in enumerate(steps):
        asset = assets.get(step.get('artifact'))
        if not asset:
            raise SystemExit('Missing stylesheet asset.')
        name = f'rules-{index:02}.sef.json'
        target = bundle / name
        subprocess.run([str(compiler), '-xsl:' + str(package / asset['path']), '-export:' + str(target), '-nogo'], check=True, timeout=120)
        styles.append({'path': name, 'sha256': hashlib.sha256(target.read_bytes()).hexdigest(),
                       'sourceArtifact': step['artifact'], 'sourceSha256': asset['sha256'].lower()})
    processes = profile.get('processIdentifiers')
    profiles = []
    for document in profile['documentIdentifiers']:
        for process in processes or [None]:
            profiles.append({'rootName': syntax[0], 'rootNamespace': syntax[1], 'documentIdentifier': document,
                             'processIdentifier': process, 'processIndependent': processes is None})
    descriptor = {'schemaVersion': 1, 'sourceManifestSha256': manifest_hash, 'sourceStandard': manifest['standard'],
                  'sourceVersion': manifest['version'], 'schemaDescriptorSha256': args.schema_descriptor_sha256.lower(),
                  'profiles': profiles, 'stylesheets': styles, 'severityOverrides': profile.get('severityOverrides', {})}
    raw = (json.dumps(descriptor, indent=2, ensure_ascii=False) + '\n').encode()
    (bundle / 'browser-rules.json').write_bytes(raw)
    bundle.rename(output)
print('Independently review and trust browser rule descriptor SHA-256:', hashlib.sha256(raw).hexdigest())
