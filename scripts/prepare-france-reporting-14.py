#!/usr/bin/env python3
"""Import the pinned FNFE 1.4.0.04 Flux 10 executable assets into project-local var/."""
import argparse
import hashlib
import io
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
COMMIT = '97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d'
ARCHIVE_HASH = '8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467'
PREFIX = 'France_RFE-' + COMMIT + '/FNFE_RFE_INVOICE/Flux10/'
ASSETS = {
    'Flux10.xslt': '16af5027a6d515af6533ed58babdaf4feb3e0d06d9aab02782f9ac36ddb4879f',
    'xsd/ereporting.xsd': 'b6e355094f08e9d90dd6bfaed42319ef490f4dc1a11b1b6b7473b9c35b27d546',
    'xsd/parametre.xsd': '5971f3f2080e7057a4034121703ebdf403dda0d8f0e41e33987dc432c8671bad',
    'xsd/payment.xsd': 'bf41d73aad46efdf8a26699f6dc7777f54051d8795f85faf1272cd2095b9a048',
    'xsd/report.xsd': '059cea2615bca67b07df167d3e5b65d8658477f8a12a8723d3fc227f35cb8403',
    'xsd/transaction.xsd': 'ab5139608ec5754227c37b471cdec3b7434dcb21340d9b8c8d98bfc60e6ec841',
}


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
    data = args.archive.read_bytes()
    if len(data) > 200_000_000 or hashlib.sha256(data).hexdigest() != ARCHIVE_HASH:
        raise ValueError('FNFE archive identity mismatch')
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.reporting14-', dir=output.parent) as tmp, zipfile.ZipFile(io.BytesIO(data)) as archive:
        entries = archive.infolist()
        if len(entries) > 20_000 or sum(i.file_size for i in entries) > 256_000_000:
            raise ValueError('Archive exceeds extraction limits')
        names = [PREFIX + name for name in ASSETS]
        license_name = 'France_RFE-' + COMMIT + '/LICENSE'
        bundle = Path(tmp) / 'bundle'
        bundle.mkdir()
        for name in names + [license_name]:
            selected = [i for i in entries if i.filename == name]
            if len(selected) != 1 or selected[0].file_size > 16_000_000 or (selected[0].external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError('Missing, duplicate, linked or oversized asset')
            content = archive.read(selected[0])
            relative = name[len(PREFIX):] if name != license_name else 'LICENSE'
            if relative in ASSETS and hashlib.sha256(content).hexdigest() != ASSETS[relative]:
                raise ValueError('Asset identity mismatch')
            target = bundle / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content)
        bundle.rename(output)
    print('Prepared FNFE 1.4.0.04 Flux 10 executable assets under project-local var/.')


if __name__ == '__main__':
    main()
