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
UBL_ARCHIVE_SHA256 = '2530cd107c414511c5d0462ec10f886910395abfca820db82e83d70bf01221a8'
UBL_SOURCE = 'https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31'
UBL_COMMON_BASIC = 'resources/ubl/2.1/xsd/common/UBL-CommonBasicComponents-2.1.xsd'
UBL_COMMON_BASIC_SHA256 = 'a3b349bf92e5cff26e303d2f05b7e00c884dcafcfd9e12755fb80289abf5e22e'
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('variant', choices=sorted(VARIANTS))
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--ubl-archive', type=Path, help='Pinned KoSIT archive supplying the missing unmodified UBL dependency')
    args = parser.parse_args()
    var = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new directory below project-local var/')
    if args.archive.is_symlink() or not args.archive.is_file() or args.archive.stat().st_size > 200_000_000:
        raise ValueError('Invalid source archive')
    snapshot = args.archive.read_bytes()
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != SHA256:
        raise ValueError('French public-platform archive identity mismatch')
    prefix, entry, ubl = VARIANTS[args.variant]
    ubl_basic = None
    if ubl:
        if args.ubl_archive is None or args.ubl_archive.is_symlink() or not args.ubl_archive.is_file() or args.ubl_archive.stat().st_size > 200_000_000:
            raise ValueError('The pinned UBL source archive is required')
        ubl_snapshot = args.ubl_archive.read_bytes()
        if hashlib.sha256(ubl_snapshot).hexdigest() != UBL_ARCHIVE_SHA256:
            raise ValueError('UBL source archive identity mismatch')
        with zipfile.ZipFile(io.BytesIO(ubl_snapshot)) as ubl_archive:
            members = [item for item in ubl_archive.infolist() if item.filename == UBL_COMMON_BASIC]
            if len(members) != 1 or members[0].file_size > 16_000_000 or (members[0].external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Missing or invalid UBL common basic components')
            ubl_basic = ubl_archive.read(members[0])
            if hashlib.sha256(ubl_basic).hexdigest() != UBL_COMMON_BASIC_SHA256:
                raise ValueError('UBL common basic components identity mismatch')
    archive_prefix = '3- XSD_v3.2/1 - E-reporting/' if args.variant == 'ereporting' else PREFIX + prefix
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.france-', dir=output.parent) as tmp, zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        infos = source.infolist()
        if len(infos) > 20_000 or sum(item.file_size for item in infos) > 256_000_000:
            raise ValueError('French archive exceeds extraction limits')
        selected = [item for item in infos if item.filename.startswith(archive_prefix) and item.filename.endswith('.xsd')]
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
        if ubl:
            name = 'common/UBL-CommonBasicComponents-2.1.xsd'
            if name.casefold() in seen or ubl_basic is None:
                raise ValueError('Unexpected UBL common basic component in source bundle')
            (bundle / name).write_bytes(ubl_basic)
            assets.append({'Path': name, 'Sha256': UBL_COMMON_BASIC_SHA256})
        if entry.casefold() not in seen:
            raise ValueError('Missing selected schema entry')
        signature = 'common/UBL-xmldsig-core-schema-2.1.xsd'
        if ubl and signature.casefold() not in seen:
            raise ValueError('Missing UBL signature schema')
        root_name = 'Report' if args.variant == 'ereporting' else ('CrossIndustryInvoice' if not ubl else ('CreditNote' if args.variant.endswith('creditnote') else 'Invoice'))
        root_namespace = ('' if args.variant == 'ereporting' else 'urn:oasis:names:specification:ubl:schema:xsd:' + root_name + '-2' if ubl
                          else 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100')
        descriptor = {'Manifest': {'Version': 'DGFiP-3.2-' + args.variant, 'Source': URL + ('; ' + UBL_SOURCE if ubl else ''),
                      'License': 'French public-platform and OASIS UBL releases; see upstream terms', 'Assets': assets},
                      'Entry': entry, 'RootName': root_name, 'RootNamespace': root_namespace,
                      'PreloadedSchemas': [signature] if ubl else [],
                      'TrustedInternalDtdSchemas': [signature] if ubl else []}
        raw = (json.dumps(descriptor, indent=2, ensure_ascii=False) + '\n').encode('utf-8')
        (bundle / 'schema-definition.json').write_bytes(raw)
        bundle.rename(output)
    print('Prepared', args.variant, '; independently protect this descriptor SHA-256:', hashlib.sha256(raw).hexdigest())


if __name__ == '__main__':
    main()
