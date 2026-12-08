#!/usr/bin/env python3
"""Extract verified upstream archives into a fresh, isolated staging directory."""
import hashlib
import json
import pathlib
import shutil
import stat
import tempfile
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
MAX_EXPANDED = 256 * 1024 * 1024
MAX_FILES = 20000

def extract(archive, destination):
    destination = pathlib.Path(destination)
    if destination.exists():
        raise FileExistsError(destination)
    destination.parent.mkdir(parents=True, exist_ok=True)
    staging = pathlib.Path(tempfile.mkdtemp(dir=destination.parent))
    try:
        with zipfile.ZipFile(archive) as source:
            entries = source.infolist()
            if len(entries) > MAX_FILES or sum(x.file_size for x in entries) > MAX_EXPANDED:
                raise ValueError("Archive limits exceeded")
            seen = set()
            for item in entries:
                name = item.filename.removesuffix("/")
                parts = name.split("/")
                if any(p in ("", ".", "..") or ":" in p or "\\" in p or p.endswith((" ", ".")) for p in parts):
                    raise ValueError("Unsafe archive path: " + name)
                key = name.casefold()
                if key in seen:
                    raise ValueError("Duplicate archive path: " + name)
                seen.add(key)
                mode = stat.S_IFMT(item.external_attr >> 16)
                if mode not in (0, stat.S_IFREG, stat.S_IFDIR):
                    raise ValueError("Unsupported archive entry type")
                target = staging.joinpath(*parts)
                if item.is_dir():
                    target.mkdir(parents=True, exist_ok=True)
                else:
                    target.parent.mkdir(parents=True, exist_ok=True)
                    with source.open(item) as inp, target.open("xb") as out:
                        shutil.copyfileobj(inp, out, 65536)
        staging.rename(destination)
    finally:
        if staging.exists():
            shutil.rmtree(staging)

def main():
    packages = json.loads((ROOT / "resources/rule-packages.lock.json").read_text())["packages"]
    base = ROOT / "resources/extracted"
    for item in packages:
        name = item["name"]
        if pathlib.Path(name).name != name or not name.endswith(".zip"):
            raise ValueError("Invalid archive name")
        archive = ROOT / "resources/downloads" / name
        with archive.open("rb") as stream:
            if archive.stat().st_size != item["size"] or hashlib.file_digest(stream, "sha256").hexdigest() != item["sha256"]:
                raise ValueError("Unverified archive: " + name)
        target = base / name.removesuffix(".zip")
        extract(archive, target)
        files = sorted(str(p.relative_to(target)) for p in target.rglob("*") if p.is_file())
        print(name, "verified files:", len(files))
        for file in files:
            if file.lower().endswith((".xsd", ".xsl", ".xslt")):
                print(" ", file)

if __name__ == "__main__":
    main()
