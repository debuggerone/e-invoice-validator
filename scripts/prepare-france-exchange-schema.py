#!/usr/bin/env python3
"""Prepare one schema-only DGFiP v3.2 exchange bundle in ignored var/."""
import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
URL = 'https://www.impots.gouv.fr/sites/default/files/media/1_metier/2_professionnel/EV/2_gestion/290_facturation_electronique/specification_externes_b2b/specifications-externes-v3.2.zip'
SHA256 = 'cd8f6e817e37f329e6f62a35aa131b78a51379bec953445b774fa8adbaaa3862'
SHA256_33 = 'fb3409c72ed61ff0346837dc6fa6dbec4f5c70f64f2e303970a87bd6b54c7be2'
PREFIX = '3- XSD_v3.2/2 - E-invoicing/'
VARIANTS = {
    'base-cii': ('F1_BASE_CII_D22B/', 'uncefact/data/standard/F1BASE_CrossIndustryInvoice_100pD22B.xsd', False),
    'full-cii': ('F1_FULL_CII_D22B/', 'uncefact/data/standard/F1FULL_CrossIndustryInvoice_100pD22B.xsd', False),
    'base-invoice': ('F1_BASE_UBL_2.1/', 'F1BASE_UBL-invoice-2.1.xsd', True),
    'base-creditnote': ('F1_BASE_UBL_2.1/', 'F1BASE_UBL-CreditNote-2.1.xsd', True),
    'full-invoice': ('F1_FULL_UBL_2.1/', 'F1FULL_UBL_invoice-2.1.xsd', True),
    'full-creditnote': ('F1_FULL_UBL_2.1/', 'F1FULL_UBL_CreditNote-2.1.xsd', True),
    'ereporting': ('', 'ereporting.xsd', False),
}


# CI can replay the exact XSD projection of the two authenticated archives.
# Pinned separately so neither a partial inventory nor a different edition is accepted.
SCHEMA_SNAPSHOTS = {
    '3.2': '2197b2d0ff6dbf72686e1fe835714056dfdc53fc2bd7234c31db064654d86057',
    '3.3': '838e783bb43975110ce48ce12a771f1650b0b0f50b581eb28d398253d20565bd',
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('variant', choices=sorted(VARIANTS))
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--document-identifier', action='append', metavar='ID',
                        help='Exact independently approved invoice profile identifier; repeat for each binding')
    parser.add_argument('--edition', choices=('3.2', '3.3'), default='3.2')
    args = parser.parse_args()
    current = args.edition == '3.3'
    if current and args.variant.endswith('-cii'):
        parser.error('DGFiP 3.3 omits the imported CII ReusableAggregateBusinessInformationEntity schema')
    digest = SHA256_33 if current else SHA256
    url = URL.replace('specifications-externes-v3.2.zip', 'specifications-externes-fe_v3.3.zip') if current else URL
    identifiers = args.document_identifier
    if identifiers is not None and (args.variant == 'ereporting' or len(identifiers) > 100 or
            any(not value.strip() or len(value) > 1024 or value != value.strip() for value in identifiers) or
            len(set(identifiers)) != len(identifiers)):
        parser.error('Invalid invoice profile bindings')
    var = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new directory below project-local var/')
    if args.archive.is_symlink() or not args.archive.is_file() or args.archive.stat().st_size > 200_000_000:
        raise ValueError('Invalid source archive')
    snapshot = args.archive.read_bytes()
    observed = hashlib.sha256(snapshot).hexdigest()
    if len(snapshot) > 200_000_000 or observed not in (digest, SCHEMA_SNAPSHOTS[args.edition]):
        raise ValueError('French public-platform archive identity mismatch')
    if observed != digest:
        print(f'Using pinned DGFiP {args.edition} schema projection {observed} from source {digest}')
    prefix, entry, ubl = VARIANTS[args.variant]
    archive_prefix = '3- XSD_v3.2/1 - E-reporting/' if args.variant == 'ereporting' else PREFIX + prefix
    if current:
        archive_prefix = archive_prefix.replace('_v3.2/', '_v3.3/').replace(' - E-', '- E-')
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.france-', dir=output.parent) as tmp, zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        infos = source.infolist()
        if len(infos) > 20_000 or sum(item.file_size for item in infos) > 256_000_000:
            raise ValueError('French archive exceeds extraction limits')
        selected = [item for item in infos if item.filename.startswith(archive_prefix) and item.filename.endswith('.xsd')]
        if args.variant == 'ereporting':
            # Only public F10 files. The nested complete draft is a different contract.
            selected = [item for item in selected if '/' not in item.filename[len(archive_prefix):]]
        if not selected or len(selected) > 200:
            raise ValueError('Unexpected schema inventory')
        bundle = Path(tmp) / 'bundle'
        bundle.mkdir()
        assets = []
        seen = set()
        for item in selected:
            name = item.filename[len(archive_prefix):]
            relative = PurePosixPath(name)
            if relative.is_absolute() or any(part in ('', '.', '..') or ':' in part or '\\' in part or part.endswith((' ', '.')) for part in relative.parts):
                raise ValueError('Unsafe schema path')
            if name.casefold() in seen or item.file_size > 16_000_000 or item.compress_size > 16_000_000 or (item.external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Duplicate, linked or oversized schema')
            seen.add(name.casefold())
            data = source.read(item)
            target = bundle.joinpath(*relative.parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            assets.append({'Path': relative.as_posix(), 'Sha256': hashlib.sha256(data).hexdigest()})
        if entry.casefold() not in seen:
            raise ValueError('Missing selected schema entry')
        signature = 'common/UBL-xmldsig-core-schema-2.1.xsd'
        if ubl and signature.casefold() not in seen:
            raise ValueError('Missing UBL signature schema')
        root_name = 'Report' if args.variant == 'ereporting' else ('CrossIndustryInvoice' if not ubl else ('CreditNote' if args.variant.endswith('creditnote') else 'Invoice'))
        root_namespace = ('' if args.variant == 'ereporting' else 'urn:oasis:names:specification:ubl:schema:xsd:' + root_name + '-2' if ubl
                          else 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100')
        canonical_basic = 'common/F1' + ('BASE' if args.variant.startswith('base-') else 'FULL') + '_UBL-CommonBasicComponents-2.1.xsd'
        aliases = {'common/UBL-CommonBasicComponents-2.1.xsd': canonical_basic} if ubl else {}
        if ubl and (canonical_basic.casefold() not in seen or 'common/ubl-commonbasiccomponents-2.1.xsd' in seen):
            raise ValueError('Unexpected UBL common basic schema inventory')
        descriptor = {'Manifest': {'Version': f'DGFiP-{args.edition}-' + args.variant, 'Source': url,
                      'License': f'License terms not identified in the supplied DGFiP v{args.edition} reporting or invoice archive', 'Assets': assets},
                      'SourceArchiveSha256': digest,
                      'Entry': entry, 'RootName': root_name, 'RootNamespace': root_namespace,
                      'PreloadedSchemas': [signature] if ubl else [],
                      'TrustedInternalDtdSchemas': [signature] if ubl else [], 'SchemaAliases': aliases}
        if identifiers is not None:
            descriptor['DocumentIdentifiers'] = identifiers
        raw = (json.dumps(descriptor, indent=2, ensure_ascii=False) + '\n').encode('utf-8')
        (bundle / 'schema-definition.json').write_bytes(raw)
        bundle.rename(output)
    print('Prepared', args.variant, '; independently protect this descriptor SHA-256:', hashlib.sha256(raw).hexdigest())


if __name__ == '__main__':
    main()
