#!/usr/bin/env python3
"""Download explicitly pinned upstream ZIPs; verify bytes before publishing local cache."""
import hashlib
import json
import pathlib
import tempfile
import urllib.request
import os
from urllib.parse import urlsplit

ROOT = pathlib.Path(__file__).resolve().parents[1]
LOCK = ROOT / "resources" / "rule-packages.lock.json"
CACHE = ROOT / "var" / "ci" / "downloads"

def main():
    packages = json.loads(LOCK.read_text(encoding="utf-8"))["packages"]
    CACHE.mkdir(parents=True, exist_ok=True)
    for item in packages:
        name = item["name"]
        source = urlsplit(item["url"])
        if source.scheme != "https" or not source.hostname or source.username or source.password:
            raise ValueError("Package source must be an authenticated HTTPS URL: " + name)
        if pathlib.Path(name).name != name or not name.endswith(".zip"):
            raise ValueError("Invalid package filename")
        target = CACHE / name
        if target.is_file() and target.stat().st_size == item["size"] and hashlib.sha256(target.read_bytes()).hexdigest() == item["sha256"]:
            print("Verified cached", name)
            continue
        fd, tmp = tempfile.mkstemp(dir=CACHE)
        try:
            with os.fdopen(fd, "wb") as out, urllib.request.urlopen(item["url"], timeout=60) as response:
                final_url = urlsplit(response.geturl())
                if final_url.scheme != "https" or not final_url.hostname or final_url.username or final_url.password:
                    raise ValueError("Package redirect must remain HTTPS: " + name)
                digest = hashlib.sha256()
                total = 0
                while chunk := response.read(65536):
                    total += len(chunk)
                    if total > item["size"]:
                        raise ValueError("Package exceeds pinned size: " + name)
                    digest.update(chunk)
                    out.write(chunk)
                if total != item["size"] or digest.hexdigest() != item["sha256"]:
                    raise ValueError("Package integrity mismatch: " + name)
            os.replace(tmp, target)
            print("Verified downloaded", name)
        finally:
            pathlib.Path(tmp).unlink(missing_ok=True)

if __name__ == "__main__":
    main()
