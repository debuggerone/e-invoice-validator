#!/usr/bin/env python3
"""Verify the exact portable ERP distribution and optional Windows installer inventory."""
import hashlib
import json
from pathlib import Path, PurePosixPath
import stat
import sys
import zipfile


def digest(stream):
    return hashlib.file_digest(stream, 'sha256').hexdigest()


def manifest(data):
    entries = {}
    for line in data.decode('ascii').splitlines():
        if len(line) < 67 or line[64:66] != '  ':
            raise ValueError('Invalid checksum entry')
        value, name = line[:64], line[66:]
        path = PurePosixPath(name)
        if len(value) != 64 or any(c not in '0123456789abcdef' for c in value) or not name or '\\' in name or path.is_absolute() or any(part in ('', '.', '..') for part in name.split('/')) or name in entries:
            raise ValueError('Unsafe or duplicate checksum entry')
        entries[name] = value
    return entries


def verify(directory, rid, expected_version=None, expected_commit=None):
    if rid not in ('linux-x64', 'win-x64'):
        raise ValueError('Unsupported release RID')
    directory = Path(directory)
    archive_name = 'einvoice-erp-' + rid + '.zip'
    installer_name = 'einvoice-cli-setup-win-x64.exe'
    expected = {archive_name} | ({installer_name} if rid == 'win-x64' else set())
    checksum_file = directory / 'SHA256SUMS'
    if not checksum_file.is_file() or checksum_file.is_symlink() or checksum_file.stat().st_size > 4096:
        raise ValueError('Invalid release checksum file')
    outer = manifest(checksum_file.read_bytes())
    if set(outer) != expected:
        raise ValueError('Unexpected release checksum inventory')
    for name, expected_hash in outer.items():
        file = directory / name
        if not file.is_file() or file.is_symlink():
            raise ValueError('Missing release artifact')
        with file.open('rb') as stream:
            if digest(stream) != expected_hash:
                raise ValueError('Release artifact checksum mismatch')
    if rid == 'win-x64':
        with (directory / installer_name).open('rb') as stream:
            if stream.read(2) != b'MZ':
                raise ValueError('Installer is not a Windows executable')
    suffix = '.exe' if rid == 'win-x64' else ''
    required = {'cli/EInvoice.Cli' + suffix, 'worker/EInvoice.Validation.Worker' + suffix,
                'api/EInvoice.Api' + suffix, 'api/wwwroot/index.html', 'api/wwwroot/app.js',
                'einvoice-server.cmd' if rid == 'win-x64' else 'einvoice-server',
                'schemas/invoice-input-v1.schema.json', 'schemas/invoice-batch-v1.schema.json',
                'schemas/existing-pdf-input-v1.schema.json', 'schemas/offline-assets-v1.schema.json', 'schemas/offline-runtime-v1.schema.json', 'dependency-sbom.cdx.json',
                'docs/openapi-erp-v1.yaml',
                'licenses/dependencies/dependency-license-inventory.json', 'licenses/dotnet/LICENSE.txt',
                'licenses/dotnet/ThirdPartyNotices.txt', 'LICENSE', 'NOTICE', 'SHA256SUMS', 'distribution.json',
                'einvoice.cmd' if rid == 'win-x64' else 'einvoice'}
    if rid == 'win-x64':
        required.add('hybrid-limiter/EInvoice.Hybrid.Limiter.exe')
    with zipfile.ZipFile(directory / archive_name) as archive:
        entries = archive.infolist()
        names = [entry.filename for entry in entries]
        if len(entries) > 20_000 or sum(entry.file_size for entry in entries) > 2_000_000_000 or len({x.lower() for x in names}) != len(names):
            raise ValueError('Invalid archive inventory')
        if not required.issubset(names):
            raise ValueError('Required portable files are missing')
        for name, maximum in (('SHA256SUMS', 5_000_000), ('distribution.json', 4096), ('dependency-sbom.cdx.json', 20_000_000)):
            if archive.getinfo(name).file_size > maximum:
                raise ValueError('Portable metadata exceeds its byte limit')
        for entry in entries:
            parts = entry.filename.split('/')
            mode = entry.external_attr >> 16
            if entry.is_dir() or len(entry.filename) > 1024 or '\\' in entry.filename or entry.filename.startswith('/') or any(x in ('', '.', '..') for x in parts) or stat.S_ISLNK(mode):
                raise ValueError('Unsafe archive entry')
            if entry.filename.lower().endswith(('.xsl', '.xslt', '.xsd', '.sch')):
                raise ValueError('Rule assets must not be redistributed without review')
        inner = manifest(archive.read('SHA256SUMS'))
        if set(inner) != set(names) - {'SHA256SUMS'}:
            raise ValueError('Unexpected portable checksum inventory')
        for name, expected_hash in inner.items():
            with archive.open(name) as stream:
                if digest(stream) != expected_hash:
                    raise ValueError('Portable file checksum mismatch')
        if json.loads(archive.read('dependency-sbom.cdx.json')).get('bomFormat') != 'CycloneDX':
            raise ValueError('Invalid portable SBOM')
        metadata = json.loads(archive.read('distribution.json'))
        if set(metadata) != {'schemaVersion', 'version', 'sourceCommit', 'rid'} or metadata['schemaVersion'] != 1 or metadata['rid'] != rid:
            raise ValueError('Invalid distribution metadata')
        if expected_version is not None and metadata['version'] != expected_version:
            raise ValueError('Distribution version mismatch')
        if expected_commit is not None and metadata['sourceCommit'] != expected_commit:
            raise ValueError('Distribution source commit mismatch')
    return True


if __name__ == '__main__':
    if len(sys.argv) not in (3, 5):
        raise SystemExit('Usage: verify-erp-distribution.py DIRECTORY linux-x64|win-x64 [VERSION COMMIT]')
    verify(sys.argv[1], sys.argv[2], *(sys.argv[3:]))
