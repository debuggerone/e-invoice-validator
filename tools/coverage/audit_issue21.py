#!/usr/bin/env python3
"""Audit Issue #21 candidate XML from PR #62 checkout, without claiming native rule coverage."""
import argparse
import hashlib
import json
from pathlib import Path
from xml.etree import ElementTree

def audit(root):
    folder = root / "tests/Conformance/generated/peppol-bis-billing/manual-batch-27"
    manifest = json.loads((folder / "manifest.json").read_text(encoding="utf-8"))
    cases = manifest["cases"]
    results = []
    seen = set()
    for case in cases:
        name = case["path"]
        if Path(name).name != name or name in seen:
            raise ValueError("unsafe or duplicate manifest path: " + name)
        seen.add(name)
        file = folder / name
        record = {"path": name, "target_rule": case["targetRule"], "expected_severity": case.get("expectedSeverity"), "exists": file.is_file(), "xml_well_formed": False, "sha256": None, "native_validation": "not_run"}
        if file.is_file():
            raw = file.read_bytes()
            record["sha256"] = hashlib.sha256(raw).hexdigest()
            try:
                ElementTree.fromstring(raw)
                record["xml_well_formed"] = True
            except ElementTree.ParseError as exc:
                record["xml_error"] = str(exc)
        results.append(record)
    extras = sorted(p.name for p in folder.glob("*.xml") if p.name not in seen)
    return {"issue": 21, "source": "PR #62 checkout", "manifest_cases": len(cases), "xml_files": len(list(folder.glob("*.xml"))), "unlisted_xml": extras, "well_formed": sum(c["xml_well_formed"] for c in results), "missing_files": sum(not c["exists"] for c in results), "verified_native_rule_coverage": None, "cases": results}

if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = audit(args.root)
    args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in result.items() if k != "cases"}, indent=2))
    if result["missing_files"] or result["unlisted_xml"]:
        raise SystemExit("manifest/file mismatch")
