#!/usr/bin/env python3
"""Fetch exact upstream Peppol rule sources; verify Git blob identity before use."""
import hashlib
import json
import pathlib
import urllib.parse
import urllib.request
import sys
import os

ROOT = pathlib.Path(__file__).resolve().parents[1]
VERSION = os.environ.get("PEPPOL_RULE_VERSION", "3.0.22")
if VERSION not in ("3.0.22", "3.1.0"):
    raise ValueError("Unsupported Peppol version")
SHARED = ROOT / ("resources/peppol-3.1.0" if VERSION == "3.1.0" else "resources/validation-rules/resources/validation-rules/peppol/3.0.22")
LOCK = json.loads((SHARED / "source-lock.json").read_text(encoding="utf-8"))
COMMIT = LOCK["commit"]
FILES = [(pathlib.PurePosixPath(item["path"]).name,item["gitBlobSha1"],item["size"],item["sha256"]) for item in LOCK["files"]]
BASE = "https://raw.githubusercontent.com/OpenPEPPOL/peppol-bis-invoice-3/" + COMMIT + "/rules/sch/"

def main():
    root = pathlib.Path(sys.argv[1])
    root.mkdir(parents=True, exist_ok=True)
    inventory = {}
    for name, expected, size, expected_sha256 in FILES:
        with urllib.request.urlopen(BASE + name, timeout=60) as response:
            if urllib.parse.urlsplit(response.geturl()).scheme != "https":
                raise ValueError("Rule source redirected outside HTTPS")
            data = response.read(size + 1)
        if len(data) != size or hashlib.sha256(data).hexdigest() != expected_sha256 or hashlib.sha1(f"blob {size}\\0".replace("\\0", "\x00").encode() + data).hexdigest() != expected:
            raise ValueError("Upstream source mismatch: " + name)
        (root / name).write_bytes(data)
        inventory[name] = hashlib.sha256(data).hexdigest()
    (root / "sha256-observed.json").write_text(json.dumps(inventory, indent=2) + "\n")
    print(json.dumps(inventory, indent=2))

if __name__ == "__main__":
    main()
