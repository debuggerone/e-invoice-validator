#!/usr/bin/env python3
"""Download hash-pinned OpenPeppol eDelivery identifier lists into project-local var/."""
import hashlib
from pathlib import Path
from urllib.parse import quote
from urllib.request import urlopen

commit = "f553ec52aab4bcd07f1b88ff4f5f2a75b4af86f2"
files = {
    "Participant identifier schemes": "56286477c7758c4fa21b88e70592cd4b2e5e5e73a71e3238085a866dd20ad7b4",
    "Document types": "588c1b3c05736253ae23695b49b9f7f388e477fe8e20d1e60f28b2056bd1ebc4",
    "Processes": "dc28473a46be3894906ba49ced8a1504da0e393eab7c0c0a781b78315bb3b5c2",
}
destination = Path(__file__).resolve().parent.parent / "var" / "peppol-codelists-9.8"
destination.mkdir(parents=True, exist_ok=True)
for name, digest in files.items():
    filename = f"Peppol Code Lists - {name} v9.8.json"
    url = f"https://raw.githubusercontent.com/OpenPEPPOL/edec-codelists/{commit}/publication/v9.8/{quote(filename)}"
    with urlopen(url, timeout=30) as response:
        content = response.read(5_000_001)
    if len(content) > 5_000_000 or hashlib.sha256(content).hexdigest() != digest:
        raise ValueError(f"Invalid pinned OpenPeppol code list: {name}")
    temporary = destination / (name + ".json.tmp")
    temporary.write_bytes(content)
    temporary.replace(destination / (name + ".json"))
