#!/usr/bin/env python3
"""Combine verified Factur-X 1.10 assets and historical FNFE French stylesheets locally."""
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
INDEX = ROOT / 'resources/facturx-1.10.0/source-index.json'
COMMIT = '97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d'
FNFE_SHA256 = '8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467'
FNFE_URL = 'https://github.com/fnfempe/France_RFE/archive/' + COMMIT + '.zip'
FNFE_PREFIX = 'France_RFE-' + COMMIT + '/FNFE_RFE_INVOICE/Factur-X/'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('facturx_package', type=Path)
    parser.add_argument('fnfe_archive', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    var = (ROOT / 'var').resolve()
    source = args.facturx_package.resolve()
    output = args.output.resolve()
    if not source.is_relative_to(var) or not source.is_dir() or not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Input and new output must be below project-local var/')
    if args.fnfe_archive.is_symlink() or not args.fnfe_archive.is_file() or args.fnfe_archive.stat().st_size > 200_000_000:
        raise ValueError('Invalid FNFE archive')
    snapshot = args.fnfe_archive.read_bytes()
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != FNFE_SHA256:
        raise ValueError('FNFE archive identity mismatch')
    index = json.loads(INDEX.read_text(encoding='utf-8'))
    manifest_path = source / 'manifest.json'
    if manifest_path.is_symlink() or json.loads(manifest_path.read_text(encoding='utf-8')) != index['manifest']:
        raise ValueError('Factur-X source manifest differs from pinned definitions')
    manifest = index['manifest']
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.fr15-', dir=output.parent) as temp, zipfile.ZipFile(io.BytesIO(snapshot)) as archive:
        infos = archive.infolist()
        if len(infos) > 20_000 or sum(i.file_size for i in infos) > 256_000_000:
            raise ValueError('FNFE archive exceeds limits')
        bundle = Path(temp) / 'bundle'
        bundle.mkdir()
        for asset in manifest['artifacts'].values():
            relative = PurePosixPath(asset['path'])
            if relative.is_absolute() or any(p in ('', '.', '..') or ':' in p or '\\' in p for p in relative.parts):
                raise ValueError('Unsafe source asset path')
            file = source.joinpath(*relative.parts)
            if file.is_symlink() or any(parent.is_symlink() for parent in file.parents if parent != source and parent.is_relative_to(source)) or not file.is_file() or file.stat().st_size > 16_000_000:
                raise ValueError('Invalid source asset')
            data = file.read_bytes()
            if hashlib.sha256(data).hexdigest() != asset['sha256']:
                raise ValueError('Factur-X source asset identity mismatch')
            target = bundle.joinpath(*relative.parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
        manifest['profiles'] = {name: manifest['profiles'][name] for name in ('BASICWL', 'EN16931', 'EXTENDED')}
        manifest['standard'] = 'france-invoice'
        manifest['version'] = '1.5-partial-facturx-1.10.0'
        for profile in manifest['profiles']:
            name = FNFE_PREFIX + profile + '/2xslt/BR-FR-Flux2-Schematron-CII.xslt'
            matching = [i for i in infos if i.filename == name]
            if len(matching) != 1 or matching[0].file_size > 16_000_000 or (matching[0].external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Missing or invalid FNFE French rules')
            data = archive.read(matching[0])
            relative = 'france/' + profile + '/BR-FR-Flux2-Schematron-CII.xslt'
            target = bundle / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            key = 'fnfe-' + profile
            manifest['artifacts'][key] = {'path': relative, 'sha256': hashlib.sha256(data).hexdigest(),
                'source': FNFE_URL, 'license': 'FNFE-MPE release; see upstream notices and asset terms', 'distribution': 'download'}
            manifest['profiles'][profile]['steps'].append({'id': 'historical-france-rules', 'type': 'xslt', 'artifact': key,
                'dependencies': [], 'resultFormat': 'svrl', 'onFailure': 'continue'})
        (bundle / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
        bundle.rename(output)
    print('Prepared explicitly partial AFNOR 1.5 / Factur-X 1.10 composite under var/')


if __name__ == '__main__':
    main()
