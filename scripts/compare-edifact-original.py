#!/usr/bin/env python3
"""Compare a private UNECE ZIP with the corresponding frozen directory, without extracting it."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import zipfile

PINS = {
    "D96A": "f5f308c81c28e34f15712ae94190b2f6a519121cf9b1b20d8207316b406120ff",
    "D22A": "1ea8ca9c8bb3eba084bac7aef89dd0b6602c9c9cd3f7d4bae485746866a6bc8e",
}
LIMIT = 128 * 1024 * 1024


def inventory(path):
    if path.is_symlink() or path.stat().st_size > LIMIT:
        raise ValueError("Invalid archive")
    raw = path.read_bytes()
    leaves = {}
    remaining = LIMIT
    count = 0

    def visit(data, prefix, depth):
        nonlocal remaining, count
        if depth > 3:
            raise ValueError("Excessive nesting")
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            for info in archive.infolist():
                count += 1
                remaining -= info.file_size
                if remaining < 0 or count > 10000:
                    raise ValueError("Directory exceeds inventory limit")
                if info.is_dir():
                    continue
                name = prefix + info.filename
                content = archive.read(info)
                if name.lower().endswith(".zip"):
                    visit(content, name + "/", depth + 1)
                else:
                    leaves.setdefault(hashlib.sha256(content).hexdigest(), []).append(name)
    visit(raw, "", 0)
    if not leaves:
        raise ValueError("Empty inventory")
    return hashlib.sha256(raw).hexdigest(), leaves


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("edition", choices=PINS)
    parser.add_argument("pinned", type=Path)
    parser.add_argument("original", type=Path)
    args = parser.parse_args()
    digest, left = inventory(args.pinned)
    if digest != PINS[args.edition]:
        parser.error("Third-party input does not match the selected edition")
    original, right = inventory(args.original)
    print(json.dumps({"directory": args.edition, "pinned": digest, "original": original,
                      "identicalArchive": digest == original,
                      "differentMembers": [{"sha256": key, "pinned": sorted(left.get(key, [])),
                                            "original": sorted(right.get(key, []))}
                                           for key in sorted(left.keys() | right.keys())
                                           if sorted(left.get(key, [])) != sorted(right.get(key, []))]}, indent=2))


if __name__ == "__main__":
    main()
