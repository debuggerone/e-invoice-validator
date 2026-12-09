#!/usr/bin/env python3
"""Extract declared Schematron rule IDs from verified, pinned archive members.

This is a static declaration inventory, not evidence that any rule executes or
has a passing test fixture. XPath expressions are never evaluated.
"""
import argparse
import json
from pathlib import Path
from xml.etree import ElementTree as ET
from zipfile import ZipFile

import importlib.util

module_path = Path(__file__).with_name('inventory-rule-archives.py')
spec = importlib.util.spec_from_file_location('inventory_rule_archives', module_path)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
inventory, ROOT = module.inventory, module.ROOT

SCHEMATRON = "http://purl.oclc.org/dsdl/schematron"
XSLT = "http://www.w3.org/1999/XSL/Transform"
MAX_XML = 20_000_000

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--lock", type=Path, default=ROOT / "resources/rule-packages.lock.json")
    parser.add_argument("--cache", type=Path, default=ROOT / "resources/downloads")
    parser.add_argument("--output", type=Path, default=Path("schematron-rule-ids.json"))
    args = parser.parse_args()
    assets = inventory(args.lock, args.cache)
    records = []
    for asset in assets:
        if asset["kind"] not in ("schematron", "xslt"):
            continue
        with ZipFile(args.cache / asset["archive"]) as archive:
            with archive.open(asset["path"]) as member:
                data = member.read(MAX_XML + 1)
        if len(data) > MAX_XML:
            raise ValueError(f"Oversized XML: {asset['path']}")
        try:
            root = ET.fromstring(data)
        except ET.ParseError as exc:
            raise ValueError(f"Malformed XML: {asset['path']}") from exc
        for element in root.iter():
            if element.tag in (f"{{{SCHEMATRON}}}assert", f"{{{SCHEMATRON}}}report"):
                rule_id = element.get("id")
                kind = element.tag.split("}")[-1]
            elif element.tag == f"{{{XSLT}}}template":
                # XSLT templates are not equivalent to Schematron rule assertions.
                continue
            else:
                continue
            if rule_id:
                records.append({"family": asset["family"], "version": asset["version"],
                                "archive": asset["archive"], "path": asset["path"],
                                "rule_id": rule_id, "kind": kind,
                                "verified_executable": False})
    records.sort(key=lambda r: (r["archive"], r["path"], r["rule_id"], r["kind"]))
    args.output.write_text(json.dumps({"schemaVersion": 1, "declarations": records},
                                      indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"Found {len(records)} declared Schematron IDs; execution coverage not asserted")

if __name__ == "__main__":
    main()
