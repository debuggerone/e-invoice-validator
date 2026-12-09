#!/usr/bin/env python3
"""Inventory rule-bearing files in verified, pinned ZIP archives.

No extraction, execution, network access or implicit fallback. JSON output is
stable and includes package provenance and SHA-256 for each ZIP member.
"""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
from zipfile import ZipFile, BadZipFile

ROOT = Path(__file__).resolve().parents[1]
EXTENSIONS = {".xsd": "xsd", ".xslt": "xslt", ".xsl": "xslt",
              ".sch": "schematron", ".xml": "xml", ".gc": "codelist",
              ".genericode": "codelist", ".csv": "codelist"}
MAX_MEMBER_BYTES = 20_000_000
MAX_PACKAGE_UNCOMPRESSED = 250_000_000

def inventory(lock_path: Path, cache: Path):
    lock = json.loads(lock_path.read_text(encoding="utf-8"))
    rows = []
    for package in lock["packages"]:
        name = package["name"]
        if PurePosixPath(name).name != name or not name.endswith(".zip"):
            raise ValueError(f"Unsafe archive name: {name}")
        archive = cache / name
        if not archive.is_file():
            raise FileNotFoundError(f"Missing pinned archive: {archive}")
        raw = archive.read_bytes()
        if len(raw) != package["size"] or hashlib.sha256(raw).hexdigest() != package["sha256"]:
            raise ValueError(f"Archive integrity mismatch: {name}")
        with ZipFile(archive) as z:
            seen = set()
            total = 0
            for entry in sorted(z.infolist(), key=lambda i: i.filename):
                if entry.is_dir():
                    continue
                path = PurePosixPath(entry.filename)
                if (path.is_absolute() or ".." in path.parts or "\\" in entry.filename
                        or entry.filename in seen):
                    raise ValueError(f"Unsafe/duplicate ZIP entry: {entry.filename}")
                seen.add(entry.filename)
                total += entry.file_size
                if entry.file_size > MAX_MEMBER_BYTES or total > MAX_PACKAGE_UNCOMPRESSED:
                    raise ValueError(f"ZIP size limit exceeded: {name}")
                kind = EXTENSIONS.get(path.suffix.lower())
                if not kind:
                    continue
                digest = hashlib.sha256()
                with z.open(entry) as stream:
                    while chunk := stream.read(65536):
                        digest.update(chunk)
                rows.append({"family": package["family"], "version": package["version"],
                             "archive": name, "path": entry.filename, "kind": kind,
                             "bytes": entry.file_size, "sha256": digest.hexdigest(),
                             "rule_ids_verified": False})
    return rows

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--lock", type=Path, default=ROOT / "resources/rule-packages.lock.json")
    parser.add_argument("--cache", type=Path, default=ROOT / "resources/downloads")
    parser.add_argument("--output", type=Path, default=Path("rule-asset-inventory.json"))
    args = parser.parse_args()
    rows = inventory(args.lock, args.cache)
    args.output.write_text(json.dumps({"schemaVersion": 1, "assets": rows},
                                      indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"Inventoried {len(rows)} rule-related archive members into {args.output}")

if __name__ == "__main__":
    main()
