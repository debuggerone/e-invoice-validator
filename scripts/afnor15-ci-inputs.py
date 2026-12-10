#!/usr/bin/env python3
"""Transfer only licensed AFNOR 1.5 XML examples and derived code lists via test secrets."""
import argparse
import base64
import hashlib
import io
import json
import lzma
import os
from pathlib import Path
import struct
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
INDEX = ROOT / 'resources/france/afnor-1.5-examples-index.json'
NAMES = [f'AFNOR15_{i:02}' for i in range(1, 17)]
MAX_BYTES = 8_000_000


def expected(index):
    yield 'codelists.json', index['codelistsSha256']
    for number, item in enumerate(index['examples']):
        yield f'examples/{number:03}.xml', item['sha256']


def create(archive_path, descriptor_path):
    index = json.loads(INDEX.read_text(encoding='utf-8'))
    if archive_path.is_symlink() or not archive_path.is_file() or archive_path.stat().st_size > 200_000_000:
        raise ValueError('Invalid source archive')
    snapshot = archive_path.read_bytes()
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != index['archiveSha256']:
        raise ValueError('Source archive identity mismatch')
    if descriptor_path.is_symlink() or not descriptor_path.is_file() or descriptor_path.stat().st_size > 16_000_000:
        raise ValueError('Invalid private code lists')
    descriptor = descriptor_path.read_bytes()
    if hashlib.sha256(descriptor).hexdigest() != index['codelistsSha256']:
        raise ValueError('Private code-list identity mismatch')
    data = bytearray(struct.pack('>I', len(descriptor)))
    data.extend(descriptor)
    with zipfile.ZipFile(io.BytesIO(snapshot)) as archive:
        for item in index['examples']:
            info = archive.getinfo(item['archivePath'])
            if info.file_size != item['bytes'] or info.file_size > 1_000_000 or (info.external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Invalid example member')
            content = archive.read(info)
            if hashlib.sha256(content).hexdigest() != item['sha256']:
                raise ValueError('Example identity mismatch')
            data.extend(struct.pack('>I', len(content)))
            data.extend(content)
    if len(data) > MAX_BYTES:
        raise ValueError('Private input exceeds size limit')
    encoded = base64.b64encode(lzma.compress(data))
    chunks = [encoded[i:i + 40_000] for i in range(0, len(encoded), 40_000)]
    if not 1 <= len(chunks) <= len(NAMES):
        raise ValueError('Private input exceeds secret capacity')
    return chunks


def provision(archive, descriptor, repository):
    chunks = create(archive, descriptor)
    for name, chunk in zip(NAMES, chunks):
        subprocess.run(['gh', 'secret', 'set', name, '--repo', repository, '--env', 'test'], input=chunk, check=True)
    subprocess.run(['gh', 'secret', 'set', 'AFNOR15_PARTS', '--repo', repository, '--env', 'test'],
                   input=str(len(chunks)).encode('ascii'), check=True)
    print('Provisioned protected AFNOR 1.5 inputs:', len(chunks), 'secret parts')


def restore(destination):
    index = json.loads(INDEX.read_text(encoding='utf-8'))
    count = int(os.environ['AFNOR15_PARTS'])
    if not 1 <= count <= len(NAMES):
        raise ValueError('Invalid secret part count')
    encoded = ''.join(os.environ[name] for name in NAMES[:count]).encode('ascii')
    decoder = lzma.LZMADecompressor(memlimit=128 * 1024 * 1024)
    data = decoder.decompress(base64.b64decode(encoded, validate=True), max_length=MAX_BYTES + 1)
    if not decoder.eof or decoder.unused_data or len(data) > MAX_BYTES:
        raise ValueError('Invalid compressed private input')
    var = (ROOT / 'var').resolve()
    root = destination.resolve()
    if not root.is_relative_to(var) or root == var or root.exists():
        raise ValueError('Destination must be new and below project-local var/')
    root.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.afnor15-', dir=root.parent) as tmp:
        staging = Path(tmp) / 'bundle'
        staging.mkdir(mode=0o700)
        cursor = 0
        for name, digest in expected(index):
            if cursor + 4 > len(data):
                raise ValueError('Truncated private input')
            length, = struct.unpack_from('>I', data, cursor)
            cursor += 4
            content = data[cursor:cursor + length]
            cursor += length
            if len(content) != length or hashlib.sha256(content).hexdigest() != digest:
                raise ValueError('Invalid private input member')
            target = staging / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content)
        if cursor != len(data):
            raise ValueError('Unexpected trailing private input')
        staging.rename(root)
    print('Restored verified AFNOR 1.5 inputs in project-local var/')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest='command', required=True)
    upload = sub.add_parser('provision')
    upload.add_argument('archive', type=Path)
    upload.add_argument('descriptor', type=Path)
    upload.add_argument('--repository', required=True)
    download = sub.add_parser('restore')
    download.add_argument('destination', type=Path)
    args = parser.parse_args()
    if args.command == 'provision':
        provision(args.archive, args.descriptor, args.repository)
    else:
        restore(args.destination)
