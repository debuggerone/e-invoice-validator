#!/usr/bin/env python3
"""Download pinned official PINT archives into project-local private storage."""
import argparse
import hashlib
import json
from pathlib import Path
import tempfile
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parents[1]

DESTINATION = ROOT / 'var/upstream/pint'
LIMIT = 100_000_000


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--jurisdiction', action='append', default=[])
    parser.add_argument('--edition', choices=('1.1.3', '1.1.4'), default='1.1.3')
    args = parser.parse_args()
    config = json.loads((ROOT / f'resources/pint-{args.edition}/sources.json').read_text(encoding='utf-8'))
    if config['version'] != args.edition:
        raise ValueError('PINT lock edition mismatch')
    DESTINATION.mkdir(parents=True, exist_ok=True)
    if set(args.jurisdiction) - config['jurisdictions'].keys():
        parser.error('Unknown jurisdiction')
    for name, info in config['jurisdictions'].items():
        if args.jurisdiction and name not in args.jurisdiction:
            continue
        path = DESTINATION / (name + '-' + info['version'] + '.zip')
        if path.exists() or path.is_symlink():
            if path.is_symlink() or not path.is_file() or path.stat().st_size > LIMIT:
                raise ValueError('Existing PINT archive is linked, invalid or oversized: ' + name)
            digest = hashlib.sha256()
            size = 0
            with path.open('rb') as existing:
                while chunk := existing.read(1024 * 1024):
                    size += len(chunk)
                    if size > LIMIT:
                        raise ValueError('Existing PINT archive exceeds size limit: ' + name)
                    digest.update(chunk)
            if digest.hexdigest() != info['sha256']:
                raise ValueError('Existing PINT archive does not match pinned SHA-256: ' + name)
            print('Reused verified PINT archive:', name)
            continue
        temporary = None
        try:
            request = urllib.request.Request(info['url'], headers={'User-Agent': 'e-invoice-validator'})
            with urllib.request.urlopen(request, timeout=60) as response:
                if urllib.parse.urlsplit(response.geturl()).scheme != 'https':
                    raise ValueError('PINT archive redirected outside HTTPS')
                digest = hashlib.sha256()
                size = 0
                with tempfile.NamedTemporaryFile(mode='wb', prefix=path.name + '.', suffix='.download', dir=DESTINATION, delete=False) as target:
                    temporary = Path(target.name)
                    while True:
                        chunk = response.read(1024 * 1024)
                        if not chunk:
                            break
                        size += len(chunk)
                        if size > LIMIT:
                            raise ValueError('PINT archive exceeds size limit')
                        digest.update(chunk)
                        target.write(chunk)
                if digest.hexdigest() != info['sha256']:
                    raise ValueError('PINT archive does not match pinned SHA-256: ' + name)
            temporary.replace(path)
            print('Fetched verified PINT archive:', name)
        finally:
            if temporary is not None:
                temporary.unlink(missing_ok=True)


if __name__ == '__main__':
    main()
