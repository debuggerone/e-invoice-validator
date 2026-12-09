#!/usr/bin/env python3
"""Check static UBL CreditNote candidate corpus integrity without claiming validation.

Only XML structure and manifest coherence are checked. Rule evidence requires
profile-specific XSD and native Schematron replay in CI.
"""
import argparse
import json
from pathlib import Path
import xml.etree.ElementTree as ET

CREDIT = "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote"
CBC = "{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}"


def inspect(directory: Path):
    manifest = json.loads((directory / "manifest.json").read_text(encoding="utf-8"))
    if manifest["standard"] != "EN16931" or manifest["syntax"] != "UBL CreditNote":
        raise ValueError("Wrong profile")
    cases = manifest["cases"]
    names = [case["path"] for case in cases]
    if len(names) != len(set(names)) or set(names) != {p.name for p in directory.glob("*.xml")}:
        raise ValueError("Manifest and XML file set differ")
    if not cases:
        raise ValueError("No cases")
    for case in cases:
        path = directory / case["path"]
        if path.resolve().parent != directory.resolve():
            raise ValueError("Unsafe path")
        root = ET.parse(path).getroot()
        if root.tag != CREDIT:
            raise ValueError("Not a UBL CreditNote: " + case["path"])
        if root.find(CBC + "CustomizationID") is None:
            raise ValueError("Missing customization identifier: " + case["path"])
    return len(cases)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--directory", type=Path, default=Path("tests/Conformance/generated/en16931-ubl-creditnote"))
    args = parser.parse_args()
    print(f"{inspect(args.directory)} CreditNote XML candidates structurally inventoried (not validated)")


if __name__ == "__main__":
    main()
