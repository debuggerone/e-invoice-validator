#!/usr/bin/env python3
"""Supply only the 57 pinned example XMLs to a protected Actions environment."""
import argparse
import base64
import hashlib
import json
import lzma
import os
from pathlib import Path
import struct
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
INDEX = ROOT / "docs/validation/inventories/zugferd-official-examples-2.5.2.json"
NAMES = [f"ZUGFERD_EXAMPLES_{i}" for i in range(1, 13)]
CHUNK = 40_000
MAX = 4_000_000


def provision(archive, repository):
    index = json.loads(INDEX.read_text(encoding="utf-8"))
    data = bytearray()
    with archive.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != index["archive_sha256"]:
            raise ValueError("Unexpected FeRD archive")
        with zipfile.ZipFile(source) as bundle:
            for example in index["examples"]:
                xml = bundle.read("Beispiele/" + example["path"])
                if hashlib.sha256(xml).hexdigest() != example["sha256"]:
                    raise ValueError("Example differs from pinned inventory")
                data.extend(struct.pack(">I", len(xml)))
                data.extend(xml)
    encoded = base64.b64encode(lzma.compress(data))
    chunks = [encoded[i:i+CHUNK] for i in range(0, len(encoded), CHUNK)]
    if not 1 <= len(chunks) <= len(NAMES) or len(data) > MAX:
        raise ValueError("Private example transfer exceeds limits")
    # Change the manifest last. CI validates every example hash even after interrupted provisioning.
    for name, chunk in zip(NAMES, chunks):
        subprocess.run(["gh", "secret", "set", name, "--repo", repository, "--env", "test"], input=chunk, check=True)
    subprocess.run(["gh", "secret", "set", "ZUGFERD_EXAMPLES_PARTS", "--repo", repository, "--env", "test"],
                   input=str(len(chunks)).encode("ascii"), check=True)


def restore(destination):
    index = json.loads(INDEX.read_text(encoding="utf-8"))
    count = int(os.environ["ZUGFERD_EXAMPLES_PARTS"])
    if not 1 <= count <= len(NAMES) or len(index["examples"]) != 57:
        raise ValueError("Unexpected private example inventory")
    encoded = "".join(os.environ[n] for n in NAMES[:count])
    if len(encoded) > count * CHUNK:
        raise ValueError("Example payload exceeds limit")
    decoder = lzma.LZMADecompressor(memlimit=96 * 1024 * 1024)
    data = decoder.decompress(base64.b64decode(encoded, validate=True), max_length=MAX + 1)
    if not decoder.eof or decoder.unused_data or len(data) > MAX:
        raise ValueError("Invalid compressed example input")
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=destination.parent) as tmp:
        files = Path(tmp) / "examples"
        files.mkdir(mode=0o700)
        cursor = 0
        for example in index["examples"]:
            length, = struct.unpack_from(">I", data, cursor)
            cursor += 4
            xml = data[cursor:cursor + length]
            cursor += length
            path = Path(example["path"])
            if path.is_absolute() or ".." in path.parts or path.suffix.lower() != ".xml" or len(xml) != length:
                raise ValueError("Unexpected example entry")
            if hashlib.sha256(xml).hexdigest() != example["sha256"]:
                raise ValueError("Example fingerprint differs from the original FeRD archive")
            target = files / path
            target.parent.mkdir(parents=True, exist_ok=True)
            with target.open("xb") as output:
                output.write(xml)
        if cursor != len(data) or destination.exists():
            raise ValueError("Unexpected trailing data or existing destination")
        files.rename(destination)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    prepare = commands.add_parser("provision")
    prepare.add_argument("archive", type=Path)
    prepare.add_argument("--repository", required=True)
    unpack = commands.add_parser("restore")
    unpack.add_argument("destination", type=Path)
    args = parser.parse_args()
    if args.command == "provision":
        provision(args.archive, args.repository)
    else:
        restore(args.destination)
