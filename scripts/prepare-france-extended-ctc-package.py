#!/usr/bin/env python3
"""Prepare FNFE French CII or UBL invoice profiles under var/."""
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
PREFIX = 'France_RFE-' + COMMIT + '/FNFE_RFE_INVOICE/'
IDENTIFIER = 'urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('syntax', choices=['cii', 'ubl'])
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--profile', choices=['extended-ctc-fr', 'en16931'], default='extended-ctc-fr')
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
    mode = args.syntax.upper()
    schema_prefix = PREFIX + ('CII/1xsd-CII_D22B_uncoupled/' if mode == 'CII' else 'UBL/1xsd_UBL2.1/')
    is_base = args.profile == 'en16931'
    rule_prefix = PREFIX + mode + ('/EN16931/2xslt/' if is_base else '/EXTENDED-CTC-FR/2xslt/')
    rule_names = [('EN16931-' + mode + '-validation.xslt') if is_base else ('EXTENDED-CTC-FR-' + mode + '.xslt'), 'BR-FR-Flux2-Schematron-' + mode + '.xslt']
    identifier = 'urn:cen.eu:en16931:2017' if is_base else IDENTIFIER
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.fr-ctc-', dir=output.parent) as temp, zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        infos = source.infolist()
        if len(infos) > 20_000 or sum(i.file_size for i in infos) > 256_000_000:
            raise ValueError('Archive exceeds extraction limits')
        plan = [(i, 'syntax/' + i.filename[len(schema_prefix):]) for i in infos if i.filename.startswith(schema_prefix) and i.filename.endswith('.xsd')]
        plan += [(i, 'rules/' + i.filename[len(rule_prefix):]) for i in infos if i.filename in {rule_prefix + name for name in rule_names}]
        if not 3 <= len(plan) <= 300:
            raise ValueError('Unexpected French profile inventory')
        bundle = Path(temp) / 'bundle'
        bundle.mkdir()
        preserve_repository_license(source, COMMIT, bundle)
        assets, paths = {}, {}
        notices = []
        for item, name in plan:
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
        transforms = [paths[('rules/' + name).casefold()] for name in rule_names]
        schemas = {name: key for name, key in paths.items() if name.endswith('.xsd')}
        entries = [('cii', 'CrossIndustryInvoice', 'syntax/CrossIndustryInvoice_100pD22B.xsd')] if mode == 'CII' else [
            ('invoice', 'UblInvoice', 'syntax/maindoc/UBL-Invoice-2.1.xsd'),
            ('creditnote', 'UblCreditNote', 'syntax/maindoc/UBL-CreditNote-2.1.xsd')]
        profiles = {}
        for name, syntax, schema in entries:
            entry = paths[schema.casefold()]
            xsd = {'id': 'xsd', 'type': 'xsd', 'artifact': entry,
                   'dependencies': [value for value in schemas.values() if value != entry],
                   'resultFormat': 'schema-diagnostics', 'onFailure': 'stop'}
            if mode == 'UBL':
                signature = paths['syntax/common/ubl-xmldsig-core-schema-2.1.xsd']
                xsd['preloadedSchemas'] = [signature]
                xsd['trustedInternalDtdSchemas'] = [signature]
            profiles[name] = {'syntax': syntax, 'documentIdentifiers': [identifier], 'steps': [xsd] + [
                {'id': ('en16931' if is_base else 'extended-ctc') if i == 0 else 'france-rules', 'type': 'xslt', 'artifact': transform,
                 'dependencies': [], 'resultFormat': 'svrl', 'onFailure': 'continue'}
                for i, transform in enumerate(transforms)]}
        manifest = {'schemaVersion': 1, 'standard': 'france-invoice', 'version': '1.4.0.04', 'artifacts': assets, 'profiles': profiles}
        (bundle / 'manifest.json').write_bytes((json.dumps(manifest, indent=2) + '\n').encode('utf-8'))
        bundle.rename(output)
    print('Prepared FNFE', args.profile, mode, 'under project-local var/')


if __name__ == '__main__':
    main()
