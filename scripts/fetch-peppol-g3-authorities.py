#!/usr/bin/env python3
"""Materialize published CA certificates privately using the SDK's DER fingerprints."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import ssl
import urllib.request

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("destination", type=Path)
args = parser.parse_args()
lock = Path(__file__).resolve().parents[1] / "src/Peppol.Client/peppol-g3-authorities.json"
pins = json.loads(lock.read_text(encoding="utf-8"))
with urllib.request.urlopen(pins["source"], timeout=30) as response:
    payload = response.read(2_000_001)
if len(payload) > 2_000_000:
    raise ValueError("Unexpected registry response size")
markup = json.loads(payload)["body"]["storage"]["value"]
certificates = {
    hashlib.sha256(ssl.PEM_cert_to_DER_cert(pem)).hexdigest(): pem
    for pem in re.findall(r"-----BEGIN CERTIFICATE-----.*?-----END CERTIFICATE-----", markup, re.S)
}
files = {name: certificates[digest] for name, digest in pins["authorities"].items()}
args.destination.mkdir(parents=True, exist_ok=True)
for name, pem in files.items():
    (args.destination / name).write_text(pem + "\n", encoding="ascii")
