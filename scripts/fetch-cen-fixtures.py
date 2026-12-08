#!/usr/bin/env python3
"""Fetch byte-exact pinned upstream examples for conformance probes."""
import hashlib
import json
import pathlib
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[1]
lock = json.loads((ROOT / "tests/Conformance/cen-fixtures.lock.json").read_text())
out = ROOT / "tests/Conformance/downloads"
out.mkdir(parents=True, exist_ok=True)
for item in lock["fixtures"]:
    url = "https://raw.githubusercontent.com/ConnectingEurope/eInvoicing-EN16931/" + lock["tag"] + "/" + item["path"]
    with urllib.request.urlopen(url, timeout=60) as response:
        data = response.read(item["size"] + 1)
    digest = hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()
    if len(data) != item["size"] or digest != item["gitBlob"]:
        raise ValueError("Fixture does not match pinned Git blob: " + item["path"])
    target = out / pathlib.Path(item["path"]).name
    target.write_bytes(data)
    print("Verified fixture", target.name)
