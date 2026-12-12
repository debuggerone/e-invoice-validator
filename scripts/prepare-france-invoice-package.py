#!/usr/bin/env python3
"""Prepare a historical FNFE French Factur-X 1.4 rule bundle under var/."""
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import tempfile
import zipfile
from france_upstream_notices import preserve_repository_license, record_asset_notice, write_asset_notices

ROOT = Path(__file__).resolve().parents[1]
COMMIT = '97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d'
URL = 'https://github.com/fnfempe/France_RFE/archive/' + COMMIT + '.zip'
SHA256 = '8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467'
PREFIX = 'France_RFE-' + COMMIT + '/FNFE_RFE_INVOICE/Factur-X/'
PROFILES = {
    'basicwl': ('BASICWL', 'urn:factur-x.eu:1p0:basicwl', 'FACTUR-X_BASIC-WL.xslt'),
    'en16931': ('EN16931', 'urn:cen.eu:en16931:2017', 'FACTUR-X_EN16931.xslt'),
    'extended': ('EXTENDED', 'urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended', 'FACTUR-X_EXTENDED.xslt'),
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('profile', choices=sorted(PROFILES))
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    var = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new directory below project-local var/')
    if args.archive.is_symlink() or not args.archive.is_file() or args.archive.stat().st_size > 200_000_000:
        raise ValueError('Invalid source archive')
    snapshot = args.archive.read_bytes()
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != SHA256:
        raise ValueError('FNFE archive identity mismatch')
    folder, identifier, base_xslt = PROFILES[args.profile]
    prefix = PREFIX + folder + '/'
    entry_name = '1xsd/Factur-X_' + folder + '.xsd'
    styles = ['2xslt/' + base_xslt, '2xslt/BR-FR-Flux2-Schematron-CII.xslt']
    code_database = '2xslt/' + base_xslt.removesuffix('.xslt') + '_codedb.xml'
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.cdar-', dir=output.parent) as tmp, zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        infos = source.infolist()
        if len(infos) > 20_000 or sum(i.file_size for i in infos) > 256_000_000:
            raise ValueError('Archive exceeds extraction limits')
        selected = [i for i in infos if i.filename.startswith(prefix + '1xsd/') and i.filename.endswith('.xsd')]
        selected += [i for i in infos if i.filename in {prefix + style for style in styles + [code_database]}]
        if not 2 <= len(selected) <= 100:
            raise ValueError('Unexpected French invoice asset inventory')
        bundle = Path(tmp) / 'bundle'
        bundle.mkdir()
        preserve_repository_license(source, COMMIT, bundle)
        assets = {}
        paths = {}
        notices = []
        for item in selected:
            name = item.filename[len(prefix):]
            relative = PurePosixPath(name)
            if relative.is_absolute() or any(p in ('', '.', '..') or ':' in p or '\\' in p or p.endswith((' ', '.')) for p in relative.parts):
                raise ValueError('Unsafe asset path')
            if name.casefold() in paths or item.file_size > 16_000_000 or item.compress_size > 16_000_000 or (item.external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Duplicate, linked or oversized asset')
            data = source.read(item)
            record_asset_notice(notices, name, item.filename, data)
            target = bundle.joinpath(*relative.parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            key = 'a' + hashlib.sha256(name.encode()).hexdigest()
            paths[name.casefold()] = key
            assets[key] = {'path': name, 'sha256': hashlib.sha256(data).hexdigest(), 'source': URL,
                           'license': 'FNFE-MPE release; see upstream notices and asset terms', 'distribution': 'download'}
        write_asset_notices(bundle, notices)
        entry = paths[entry_name.casefold()]
        transforms = [paths[style.casefold()] for style in styles]
        code_asset = paths[code_database.casefold()]
        manifest = {'schemaVersion': 1, 'standard': 'france-invoice', 'version': '1.4.0.04', 'artifacts': assets,
                    'profiles': {args.profile: {'syntax': 'CrossIndustryInvoice',
                        'documentIdentifiers': [identifier],
                        'steps': [{'id': 'xsd', 'type': 'xsd', 'artifact': entry,
                                   'dependencies': [v for k, v in paths.items() if k.endswith('.xsd') and v != entry],
                                   'resultFormat': 'schema-diagnostics', 'onFailure': 'stop'}] + [
                                  {'id': 'facturx' if i == 0 else 'france-rules', 'type': 'xslt', 'artifact': transform,
                                   'dependencies': [code_asset] if i == 0 else [], 'resultFormat': 'svrl', 'onFailure': 'continue'}
                                  for i, transform in enumerate(transforms)]}}}
        (bundle / 'manifest.json').write_bytes((json.dumps(manifest, indent=2) + '\n').encode('utf-8'))
        bundle.rename(output)
    print('Prepared historical FNFE Factur-X 1.4.0.04 in project-local var/')


if __name__ == '__main__':
    main()
