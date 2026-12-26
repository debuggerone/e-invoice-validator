"""Reproduce the two offline, private CI snapshots from hash-verified ministry downloads."""
import argparse
import base64
import hashlib
import io
import lzma
from pathlib import Path
import runpy
import zipfile


HERE = Path(__file__).resolve().parent
FR = runpy.run_path(str(HERE / 'prepare-france-exchange-schema.py'))
BUNDLES = runpy.run_path(str(HERE / 'restore-national-fixtures.py'))['BUNDLES']


def checked(path, expected):
    value = path.read_bytes()
    if hashlib.sha256(value).hexdigest() != expected:
        raise ValueError(f'Unexpected SHA-256 for {path.name}')
    return value


def archive(items):
    output = io.BytesIO()
    with zipfile.ZipFile(output, 'w') as bundle:
        for name, value in items:
            info = zipfile.ZipInfo(name)
            info.create_system = 3
            bundle.writestr(info, value)
    return output.getvalue()


def schemas(path, edition, digest):
    prefixes = ['3- XSD_v3.2/1 - E-reporting/'] + [
        FR['PREFIX'] + folder for folder, _, _ in FR['VARIANTS'].values() if folder]
    if edition == '3.3':
        prefixes = [p.replace('_v3.2/', '_v3.3/').replace(' - E-', '- E-') for p in prefixes]
    with zipfile.ZipFile(io.BytesIO(checked(path, digest))) as source:
        entries = [
            (n, source.read(n)) for n in source.namelist()
            if n.endswith('.xsd') and n.startswith(tuple(prefixes))
            and (not n.startswith(prefixes[0]) or '/' not in n[len(prefixes[0]):])
        ]
    snapshot = archive(entries)
    if hashlib.sha256(snapshot).hexdigest() != FR['SCHEMA_SNAPSHOTS'][edition]:
        raise ValueError(f'Unexpected DGFiP {edition} projection')
    return snapshot


def stage(name, items, output):
    prefix, count, expected = BUNDLES[name]
    stream = archive(sorted(items))
    if hashlib.sha256(stream).hexdigest() != expected:
        raise ValueError(f'Unexpected {name} inventory')
    encoded = base64.b64encode(lzma.compress(stream))
    chunks = [encoded[i:i+45000] for i in range(0, len(encoded), 45000)]
    if len(chunks) != count:
        raise ValueError('Unexpected chunk count')
    for index, chunk in enumerate(chunks, 1):
        (output / f'{prefix}_{index:02}').write_bytes(chunk)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('dgfip32', type=Path)
    parser.add_argument('dgfip33', type=Path)
    parser.add_argument('poland', type=Path)
    parser.add_argument('--example', action='store_true', required=True)
    args = parser.parse_args()
    output = HERE.parent / 'var' / 'national-fixture-secrets'
    output.mkdir(mode=0o700, parents=True, exist_ok=False)
    stage('france', [
        ('dgfip32.zip', schemas(args.dgfip32, '3.2', FR['SHA256'])),
        ('dgfip33.zip', schemas(args.dgfip33, '3.3', FR['SHA256_33'])),
    ], output)
    assets = runpy.run_path(str(HERE / 'prepare-poland.py'))['ASSETS']
    stage('poland', [(Path(url).name, checked(args.poland / Path(url).name, digest))
                     for url, digest in assets.items()], output)


if __name__ == '__main__':
    main()
