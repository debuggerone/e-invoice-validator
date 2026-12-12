#!/usr/bin/env python3
"""Install the official SaxonJS browser runtime from an independently obtained archive."""
import argparse
import hashlib
from pathlib import Path
import zipfile

ROOT = Path(__file__).resolve().parents[1]
ARCHIVE_HASH = '13cbd2e6eb0a80dcf64067e88cb5eab54a52c3a29e01fe0b156346895585845d'
MEMBERS = {
    'saxon-js/SaxonJS2.js': ('SaxonJS2.js', '9719615b0a4f9f5b614ba7070f08a3e7fae89f469be4110142f45560187e1a35'),
    'saxon-js/LICENSE.txt': ('SAXONJS-LICENSE.txt', '73f09f080333cbf539c255dc55ea706a36f31e58ccd2c8f67929a995a768204f'),
}
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('archive', type=Path)
args = parser.parse_args()
if args.archive.is_symlink() or not args.archive.is_file() or args.archive.stat().st_size > 5_000_000:
    raise SystemExit('Invalid SaxonJS archive.')
raw = args.archive.read_bytes()
if hashlib.sha256(raw).hexdigest() != ARCHIVE_HASH:
    raise SystemExit('SaxonJS archive hash mismatch.')
import io
with zipfile.ZipFile(io.BytesIO(raw)) as archive:
    contents = {}
    for member, (name, expected) in MEMBERS.items():
        data = archive.read(member)
        if len(data) > 5_000_000 or hashlib.sha256(data).hexdigest() != expected:
            raise SystemExit('SaxonJS member hash mismatch.')
        contents[name] = data
    target = ROOT / 'web/offline-validation/vendor'
    target.mkdir(exist_ok=True)
    for name, data in contents.items():
        (target / name).write_bytes(data)
print('Installed SaxonJS runtime and upstream license in', target)
