#!/usr/bin/env python3
"""Prepare the historical FNFE French CDAR 1.4 rule bundle under var/."""
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
COMMIT = '97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d'
URL = 'https://github.com/fnfempe/France_RFE/archive/' + COMMIT + '.zip'
SHA256 = '8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467'
PREFIX = 'France_RFE-' + COMMIT + '/FNFE_RFE_INVOICE/CDAR/'
ENTRY = '1xsd-CDAR_D22B_uncoupled/CrossDomainAcknowledgementAndResponse_100pD22B.xsd'
XSLT = '2xslt/BR-FR-CDV-Schematron-CDAR.xslt'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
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
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.cdar-', dir=output.parent) as tmp, zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        infos = source.infolist()
        if len(infos) > 20_000 or sum(i.file_size for i in infos) > 256_000_000:
            raise ValueError('Archive exceeds extraction limits')
        selected = [i for i in infos if i.filename.startswith(PREFIX + '1xsd-CDAR_D22B_uncoupled/') and i.filename.endswith('.xsd')]
        selected += [i for i in infos if i.filename == PREFIX + XSLT]
        if not 2 <= len(selected) <= 100:
            raise ValueError('Unexpected CDAR asset inventory')
        bundle = Path(tmp) / 'bundle'
        bundle.mkdir()
        assets = {}
        paths = {}
        for item in selected:
            name = item.filename[len(PREFIX):]
            relative = PurePosixPath(name)
            if relative.is_absolute() or any(p in ('', '.', '..') or ':' in p or '\\' in p or p.endswith((' ', '.')) for p in relative.parts):
                raise ValueError('Unsafe asset path')
            if name.casefold() in paths or item.file_size > 16_000_000 or item.compress_size > 16_000_000 or (item.external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Duplicate, linked or oversized asset')
            data = source.read(item)
            target = bundle.joinpath(*relative.parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            key = 'a' + hashlib.sha256(name.encode()).hexdigest()
            paths[name.casefold()] = key
            assets[key] = {'path': name, 'sha256': hashlib.sha256(data).hexdigest(), 'source': URL,
                           'license': 'FNFE-MPE release; see upstream notices and asset terms', 'distribution': 'download'}
        entry, transform = paths[ENTRY.casefold()], paths[XSLT.casefold()]
        manifest = {'schemaVersion': 1, 'standard': 'france-cdar', 'version': '1.4.0.04', 'artifacts': assets,
                    'profiles': {'cdar': {'syntax': 'CrossDomainAcknowledgementAndResponse',
                        'documentIdentifiers': ['urn.cpro.gouv.fr:1p0:CDV:invoice', 'urn.cpro.gouv.fr:1p0:CDV:einvoicingF2'],
                        'steps': [{'id': 'xsd', 'type': 'xsd', 'artifact': entry,
                                   'dependencies': [v for k, v in paths.items() if k.endswith('.xsd') and v != entry],
                                   'resultFormat': 'schema-diagnostics', 'onFailure': 'stop'},
                                  {'id': 'cdar-rules', 'type': 'xslt', 'artifact': transform, 'dependencies': [],
                                   'resultFormat': 'svrl', 'onFailure': 'continue'}]}}}
        (bundle / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
        bundle.rename(output)
    print('Prepared historical FNFE CDAR 1.4.0.04 in project-local var/')


if __name__ == '__main__':
    main()
