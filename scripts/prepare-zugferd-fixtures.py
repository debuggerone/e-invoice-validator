#!/usr/bin/env python3
"""Prepare official fixtures locally, without redistributing the source archive."""
import argparse
import hashlib
import pathlib
import zipfile
import xml.etree.ElementTree as ET

EXPECTED = "4d35c28b486de495b9db58581b1e5b5e38eeaf83b409e813bd8fe1ace7f7d72e"
ROOT = "{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}CrossIndustryInvoice"

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=pathlib.Path)
    parser.add_argument("destination", type=pathlib.Path)
    args = parser.parse_args()
    with args.archive.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != EXPECTED:
            raise ValueError("Unexpected official archive checksum")
        source.seek(0)
        fixtures = []
        with zipfile.ZipFile(source) as archive:
            for entry in archive.infolist():
                path = pathlib.PurePosixPath(entry.filename)
                if len(path.parts) < 3 or path.parts[0] != "Beispiele" or path.suffix.lower() != ".xml":
                    continue
                if path.parts[1][:2] not in ("0.", "1.", "2.", "3.", "4."):
                    continue
                if ".." in path.parts or "\\" in entry.filename or entry.file_size > 20_000_000:
                    raise ValueError("Unexpected fixture path or size")
                data = archive.read(entry)
                if b"<!DOCTYPE" in data.upper():
                    raise ValueError("Unexpected fixture DTD")
                if ET.fromstring(data).tag == ROOT:
                    fixtures.append((path.parts[1:], data))
        if len(fixtures) != 57 or len({p for p, _ in fixtures}) != 57:
            raise ValueError(f"Unexpected fixture inventory: {len(fixtures)}")
        args.destination.mkdir(parents=True, exist_ok=False)
        for parts, data in fixtures:
            output = args.destination.joinpath(*parts)
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes(data)
        print("Prepared 57 official ZUGFeRD invoice fixtures")

if __name__ == "__main__":
    main()
