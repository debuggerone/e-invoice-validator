#!/usr/bin/env python3
"""Require the exact SDK package set and matching nuspec version before signing."""
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
import zipfile

if len(sys.argv) != 3:
    raise SystemExit('Usage: verify-release-artifacts.py DIRECTORY VERSION')
root, version = Path(sys.argv[1]), sys.argv[2]
expected = {'einvoice.validation', 'peppol.core', 'peppol.discovery', 'peppol.client', 'einvoice.validator.sdk'}
try:
    core = tuple(int(part) for part in version.split('-', 1)[0].split('.'))
    if len(core) != 3:
        raise ValueError('Expected three version components')
except ValueError as exc:
    raise SystemExit('Invalid release version') from exc
if core >= (0, 6, 0):
    expected.update({'einvoice.edifact', 'einvoice.core', 'einvoice.pdf', 'einvoice.countries.france', 'einvoice.countries.france.pdf', 'einvoice.validation.abstractions', 'einvoice.validation.engine', 'einvoice.schematron', 'einvoice.formats.xml', 'einvoice.erp', 'einvoice.profiles', 'einvoice.testing'})
if core >= (1, 1, 0):
    expected.update({'einvoice.countries.poland', 'einvoice.ksef','einvoice.countries.norway','einvoice.countries.denmark','einvoice.countries.belgium','einvoice.countries.netherlands','einvoice.countries.switzerland','einvoice.countries.austria','einvoice.face','einvoice.countries.spain','einvoice.anaf','einvoice.countries.romania','einvoice.sdi','einvoice.countries.italy','einvoice.nav','einvoice.countries.hungary'})
if core >= (1, 2, 0):
    expected.update({'einvoice.kosit', 'einvoice.repair'})
found = set()
for package in root.glob('*.nupkg'):
    with zipfile.ZipFile(package) as archive:
        names = [name for name in archive.namelist() if name.lower().endswith('.nuspec')]
        if len(names) != 1:
            raise SystemExit(f'Invalid nuspec inventory: {package.name}')
        doc = ET.fromstring(archive.read(names[0]))
        metadata = next((node for node in doc if node.tag.rsplit('}', 1)[-1] == 'metadata'), None)
        if metadata is None:
            raise SystemExit(f'Missing metadata: {package.name}')
        fields = {node.tag.rsplit('}', 1)[-1]: (node.text or '').strip() for node in metadata}
        package_id = fields.get('id', '').lower()
        if package_id not in expected or package_id in found or fields.get('version') != version:
            raise SystemExit(f'Unexpected package ID or version: {package.name}')
        required_name = f'{fields["id"]}.{version}'
        if package.name != required_name + '.nupkg':
            raise SystemExit(f'Package filename differs from nuspec identity: {package.name}')
        symbols = root / (required_name + '.snupkg')
        if not symbols.is_file():
            raise SystemExit(f'Missing symbols for {package.name}')
        found.add(package_id)
if found != expected or len(list(root.glob('*.snupkg'))) != len(expected):
    raise SystemExit('Incomplete SDK package set')
for name in ('SHA256SUMS', 'dependency-license-inventory.json', 'dependency-sbom.cdx.json', 'vulnerabilities.json', 'validation-worker-linux-x64.tar.gz', 'einvoice-cli.tar.gz'):
    if not (root / name).is_file():
        raise SystemExit(f'Missing artifact: {name}')
