#!/usr/bin/env python3
"""Transfer only the pinned Factur-X 1.10 rule assets and five examples via test secrets."""
import argparse
import base64
import hashlib
import io
import json
import lzma
import os
from pathlib import Path, PurePosixPath
import struct
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
INDEX = ROOT / 'resources/facturx-1.10.0/source-index.json'
NAMES = [f'FACTURX110_{i:02}' for i in range(1, 17)]
CHUNK = 40_000
MAX_BYTES = 12_000_000
PROFILES = {'MINIMUM': 0, 'BASICWL': 1, 'BASIC': 2, 'EN16931': 3, 'EXTENDED': 4}


def entries(index):
    for asset in index['manifest']['artifacts'].values():
        path = PurePosixPath(asset['path'])
        if path.is_absolute() or '..' in path.parts or path.parts[0] not in PROFILES:
            raise ValueError('Unsafe asset path')
        profile = path.parts[0]
        yield 'Schema/' + str(PROFILES[profile]) + '_Factur-X_1.10.0_' + profile + '/' + '/'.join(path.parts[1:]), 'package/' + path.as_posix(), asset['sha256']
    for example in index['examples']:
        profile = example['profile']
        if profile not in ('minimum', 'basicwl', 'basic', 'en16931', 'extended'):
            raise ValueError('Unexpected profile')
        yield example['archivePath'], 'examples/' + profile + '.xml', example['sha256']


def create(archive_path):
    index = json.loads(INDEX.read_text(encoding='utf-8'))
    if archive_path.is_symlink() or not archive_path.is_file() or archive_path.stat().st_size > 200_000_000:
        raise ValueError('Invalid source archive')
    snapshot = archive_path.read_bytes()
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != index['archiveSha256']:
        raise ValueError('Source archive identity mismatch')
    data = bytearray()
    with zipfile.ZipFile(io.BytesIO(snapshot)) as archive:
        for original, _, expected in entries(index):
            info = archive.getinfo(original)
            if info.file_size > 16_000_000 or (info.external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Invalid source member')
            content = archive.read(info)
            if hashlib.sha256(content).hexdigest() != expected:
                raise ValueError('Source member identity mismatch')
            data.extend(struct.pack('>I', len(content)))
            data.extend(content)
            if len(data) > MAX_BYTES:
                raise ValueError('Private input exceeds size limit')
    encoded = base64.b64encode(lzma.compress(data))
    chunks = [encoded[i:i + CHUNK] for i in range(0, len(encoded), CHUNK)]
    if not 1 <= len(chunks) <= len(NAMES):
        raise ValueError('Private input exceeds secret capacity')
    return chunks


def provision(archive, repository):
    chunks = create(archive)
    for name, chunk in zip(NAMES, chunks):
        subprocess.run(['gh', 'secret', 'set', name, '--repo', repository, '--env', 'test'], input=chunk, check=True)
    subprocess.run(['gh', 'secret', 'set', 'FACTURX110_PARTS', '--repo', repository, '--env', 'test'],
                   input=str(len(chunks)).encode('ascii'), check=True)
    print('Provisioned protected Factur-X 1.10 inputs:', len(chunks), 'secret parts')


def restore(destination):
    index = json.loads(INDEX.read_text(encoding='utf-8'))
    count = int(os.environ['FACTURX110_PARTS'])
    if not 1 <= count <= len(NAMES):
        raise ValueError('Invalid secret part count')
    encoded = ''.join(os.environ[name] for name in NAMES[:count]).encode('ascii')
    decoder = lzma.LZMADecompressor(memlimit=128 * 1024 * 1024)
    data = decoder.decompress(base64.b64decode(encoded, validate=True), max_length=MAX_BYTES + 1)
    if not decoder.eof or decoder.unused_data or len(data) > MAX_BYTES:
        raise ValueError('Invalid compressed private input')
    root = destination.resolve()
    var = (ROOT / 'var').resolve()
    if not root.is_relative_to(var) or root == var or root.exists():
        raise ValueError('Destination must be new and below project-local var/')
    root.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.facturx110-', dir=root.parent) as tmp:
        staging = Path(tmp) / 'bundle'
        staging.mkdir(mode=0o700)
        cursor = 0
        for _, name, expected in entries(index):
            if cursor + 4 > len(data):
                raise ValueError('Truncated private input')
            length, = struct.unpack_from('>I', data, cursor)
            cursor += 4
            content = data[cursor:cursor + length]
            cursor += length
            relative = PurePosixPath(name)
            if relative.is_absolute() or '..' in relative.parts or len(content) != length or hashlib.sha256(content).hexdigest() != expected:
                raise ValueError('Invalid private input member')
            target = staging.joinpath(*relative.parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content)
        if cursor != len(data):
            raise ValueError('Unexpected trailing private input')
        (staging / 'package/manifest.json').write_text(json.dumps(index['manifest'], indent=2) + '\n', encoding='utf-8')
        staging.rename(root)
    print('Restored verified Factur-X 1.10 inputs in project-local var/')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='command', required=True)
    upload = sub.add_parser('provision')
    upload.add_argument('archive', type=Path)
    upload.add_argument('--repository', required=True)
    download = sub.add_parser('restore')
    download.add_argument('destination', type=Path)
    args = parser.parse_args()
    if args.command == 'provision':
        provision(args.archive, args.repository)
    else:
        restore(args.destination)
