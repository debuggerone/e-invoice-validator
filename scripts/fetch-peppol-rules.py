#!/usr/bin/env python3
"""Fetch exact upstream Peppol rule sources; verify Git blob identity before use."""
import hashlib
import json
import pathlib
import urllib.request
import sys

COMMIT = "38d693d71d28d813781323a6ca97324edcc4d239"
FILES = [["CEN-EN16931-UBL.sch","58de2a5dd398b192dac1ec54d0caf3bd3b1423dc",309768],["PEPPOL-EN16931-UBL.sch","378399b4008b0520d2097832d5abb876d3b5b53b",94286]]
BASE = "https://raw.githubusercontent.com/OpenPEPPOL/peppol-bis-invoice-3/" + COMMIT + "/rules/sch/"

def main():
    root = pathlib.Path(sys.argv[1])
    root.mkdir(parents=True, exist_ok=True)
    inventory = {}
    for name, expected, size in FILES:
        with urllib.request.urlopen(BASE + name, timeout=60) as response:
            data = response.read(size + 1)
        if len(data) != size or hashlib.sha1(f"blob {size}\\0".replace("\\0", "\x00").encode() + data).hexdigest() != expected:
            raise ValueError("Upstream source mismatch: " + name)
        (root / name).write_bytes(data)
        inventory[name] = hashlib.sha256(data).hexdigest()
    (root / "sha256-observed.json").write_text(json.dumps(inventory, indent=2) + "\n")
    print(json.dumps(inventory, indent=2))

if __name__ == "__main__":
    main()
