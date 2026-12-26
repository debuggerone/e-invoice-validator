"""Restore public conformance inputs from the private CI environment without publishing originals."""
import base64
import hashlib
import io
import lzma
import os
from pathlib import Path
import sys
import zipfile


BUNDLES = {
    "france": ("FR_EXCHANGE_XSD", 5, "e84333865872b4b588753964a8c0042fa8c833c2f0d10b26cb93fc871b012868"),
    "poland": ("PL_FA3", 7, "95362606e0e7da53314aa4abc815774c8707480f67df53c6cbbb6bef0b00fcb2"),
}


def restore(country):
    prefix, count, expected = BUNDLES[country]
    chunks = [os.environ.get(f"{prefix}_{n:02}", "") for n in range(1, count + 1)]
    if not any(chunks):
        print(f"No staged {country} input. Use the original publisher.")
        return
    if not all(chunks):
        raise SystemExit(f"Incomplete {country} conformance inputs")
    compressed = base64.b64decode("".join(chunks), validate=True)
    reader = lzma.LZMADecompressor(memlimit=64 * 1024**2)
    raw = reader.decompress(compressed, max_length=16 * 1024**2)
    if not reader.eof or reader.unused_data or hashlib.sha256(raw).hexdigest() != expected:
        raise SystemExit(f"Unexpected {country} conformance inventory")
    root = Path("var/ci") / country
    root.mkdir(exist_ok=True, parents=True)
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        for entry in archive.infolist():
            if Path(entry.filename).name != entry.filename or entry.compress_type != zipfile.ZIP_STORED:
                raise SystemExit("Unexpected staged asset")
            with (root / entry.filename).open("xb") as target:
                target.write(archive.read(entry))
    print(f"Restored pinned {country} conformance inputs for offline verification")


if __name__ == "__main__":
    restore(sys.argv[1])
