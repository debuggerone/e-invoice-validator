#!/usr/bin/env python3
"""Prepare one exact, independently sourced PINT package under ignored var/."""
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import zipfile
import tempfile

ROOT = Path(__file__).resolve().parents[1]



def verified_archive(path, expected):
    if path.is_symlink() or not path.is_file() or path.stat().st_size > 200_000_000:
        raise ValueError('Missing, linked or oversized source archive')
    snapshot = path.read_bytes()
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != expected:
        raise ValueError('Source archive does not match the pinned SHA-256')
    archive = zipfile.ZipFile(io.BytesIO(snapshot))
    if len(archive.infolist()) > 20_000 or sum(item.file_size for item in archive.infolist()) > 256_000_000:
        archive.close()
        raise ValueError('Archive expanded size or entry count exceeds limits')
    return archive


def member(archive, name):
    entries = [item for item in archive.infolist() if item.filename == name]
    if len(entries) != 1 or entries[0].is_dir() or entries[0].file_size > 16_000_000 or entries[0].compress_size > 16_000_000:
        raise ValueError('Missing, duplicate or oversized archive member: ' + name)
    if (entries[0].external_attr >> 16) & 0o170000 == 0o120000:
        raise ValueError('Linked archive member is not allowed')
    return archive.read(entries[0])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('jurisdiction', type=str)
    parser.add_argument('pint_archive', type=Path)
    parser.add_argument('ubl_archive', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--edition', choices=('1.1.3', '1.1.4'), default='1.1.3')
    args = parser.parse_args()
    config = json.loads((ROOT / f'resources/pint-{args.edition}/sources.json').read_text(encoding='utf-8'))
    if config['version'] != args.edition:
        raise ValueError('PINT lock edition mismatch')
    var = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new directory below project-local var/')
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.pint-', dir=output.parent) as temporary:
        staging = Path(temporary) / 'bundle'
        if args.jurisdiction not in config['jurisdictions']:
            parser.error('Unknown jurisdiction')
        source = config['jurisdictions'][args.jurisdiction]
        assets = {}
        with verified_archive(args.pint_archive, source['sha256']) as pint, verified_archive(args.ubl_archive, config['ubl']['sha256']) as ubl:
            prefix = config['ubl']['prefix']
            schemas = sorted(item.filename for item in ubl.infolist() if item.filename.startswith(prefix) and item.filename.endswith('.xsd'))
            if not schemas or len(schemas) > 200:
                raise ValueError('Unexpected UBL schema inventory')
            plan = []
            for name in schemas:
                rel = PurePosixPath('syntax/ubl') / PurePosixPath(name[len(prefix):])
                plan.append((ubl, name, rel, config['ubl']['url'], 'See upstream KoSIT and UBL terms'))
            for transaction in source['transactions']:
                # Japan's published bundle ships one shared pair of stylesheets for
                # invoice and credit note; both document roots are covered by them.
                if args.jurisdiction == 'jp' and transaction == 'creditnote':
                    continue
                base = 'trn-' + transaction + '/'
                names = sorted(item.filename for item in pint.infolist() if item.filename.startswith(base) and
                    (item.filename.endswith('.gc') or item.filename.endswith('.sch') or item.filename.endswith('.xslt')))
                if not names or len(names) > 100:
                    raise ValueError('Unexpected PINT transaction inventory')
                for name in names:
                    if 'members' in source and source['members'].get(name) != hashlib.sha256(member(pint, name)).hexdigest():
                        raise ValueError('PINT member checksum mismatch: ' + name)
                    plan.append((pint, name, PurePosixPath('pint') / PurePosixPath(name), source['url'], 'OpenPeppol; see upstream terms'))
            if len(plan) > 500:
                raise ValueError('Too many package assets')
            staging.mkdir(parents=True)
            seen_paths = set()
            for archive, name, rel, url, license_name in plan:
                if rel.is_absolute() or '..' in rel.parts or any(part in ('', '.') or ':' in part or '\\' in part or part.endswith((' ', '.')) for part in rel.parts):
                    raise ValueError('Unsafe archive path')
                normalized = rel.as_posix().casefold()
                if normalized in seen_paths:
                    raise ValueError('Duplicate package asset path')
                seen_paths.add(normalized)
                data = member(archive, name)
                path = staging.joinpath(*rel.parts)
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(data)
                key = 'a' + hashlib.sha256(rel.as_posix().encode()).hexdigest()
                if key in assets:
                    raise ValueError('Duplicate package asset')
                assets[key] = {'path': rel.as_posix(), 'sha256': hashlib.sha256(data).hexdigest(),
                               'source': url, 'license': license_name, 'distribution': 'download'}
        by_path = {item['path']: key for key, item in assets.items()}
        schema_paths = [path for path in by_path if path.startswith('syntax/ubl/')]
        profiles = {}
        for transaction in source['transactions']:
            schema = 'syntax/ubl/maindoc/UBL-' + ('Invoice' if transaction == 'invoice' else 'CreditNote') + '-2.1.xsd'
            extra = 'syntax/ubl/common/UBL-xmldsig-core-schema-2.1.xsd'
            source_transaction = 'invoice' if args.jurisdiction == 'jp' and transaction == 'creditnote' else transaction
            base = 'pint/trn-' + source_transaction + '/'
            codelists = [key for path, key in by_path.items() if path.startswith(base + 'codelist/')]
            steps = [{'id': 'xsd', 'type': 'xsd', 'artifact': by_path[schema],
                      'dependencies': [by_path[path] for path in schema_paths if path != schema],
                      'preloadedSchemas': [by_path[extra]], 'trustedInternalDtdSchemas': [by_path[extra]],
                      'resultFormat': 'schema-diagnostics', 'onFailure': 'stop'}]
            for name, rule_id in [('PINT-UBL-validation-preprocessed.xslt', 'pint-shared'),
                                  ('PINT-jurisdiction-aligned-rules.xslt', 'pint-jurisdiction')]:
                steps.append({'id': rule_id, 'type': 'xslt', 'artifact': by_path[base + 'schematron/' + name],
                              'dependencies': codelists, 'resultFormat': 'svrl', 'onFailure': 'continue'})
            profiles[transaction] = {'syntax': 'UblInvoice' if transaction == 'invoice' else 'UblCreditNote',
                                     'documentIdentifiers': [source['specificationId'], *source.get('additionalSpecificationIds', [])], 'processIdentifiers': [source['processId'], *source.get('additionalProcessIds', [])], 'steps': steps}
        (staging / 'manifest.json').write_text(json.dumps({'schemaVersion': 1, 'standard': 'pint-' + args.jurisdiction,
            'version': source['version'], 'artifacts': assets, 'profiles': profiles}, indent=2) + '\n', encoding='utf-8')
        staging.rename(output)
    print('Prepared', args.jurisdiction, source['version'], 'under project-local var/')


if __name__ == '__main__':
    main()
