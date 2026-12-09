#!/usr/bin/env python3
"""Offline, dependency-free audit of ZUGFeRD BASIC WL fixtures.

Checks manifest paths, XML parsing, hashes and rule identity without
mistaking XML well-formedness for conformance validation.
"""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from pathlib import Path

DEFAULT_ROOT = Path("tests/Conformance/generated/zugferd-basic-wl")

def audit(root: Path):
    manifest = json.loads((root / "manifest.json").read_text(encoding="utf-8"))
    cases = manifest.get("cases", [])
    problems = []
    seen = set()
    entries = []
    for case in cases:
        name = case.get("path")
        if not isinstance(name, str) or not name or Path(name).is_absolute() or ".." in Path(name).parts:
            problems.append(f"Unsafe or missing fixture path: {name!r}")
            continue
        if name in seen:
            problems.append(f"Duplicate fixture: {name}")
        seen.add(name)
        file = root / name
        expected_hash = case.get("xmlSha256")
        item = {"path": name, "expectedValid": case.get("expectedValid"),
                "expectedRule": case.get("expectedRule"), "verified": case.get("verified") is True,
                "expectedSha256": expected_hash, "hashMatches": False}
        valid_hash = isinstance(expected_hash, str) and re.fullmatch(r"[0-9a-f]{64}", expected_hash) is not None
        if not valid_hash:
            problems.append(f"Missing or invalid SHA-256 for fixture: {name}")
        if not file.is_file():
            problems.append(f"Missing fixture: {name}")
            item["xmlWellFormed"] = False
        else:
            item["sha256"] = hashlib.sha256(file.read_bytes()).hexdigest()
            item["hashMatches"] = valid_hash and item["sha256"] == expected_hash
            if valid_hash and not item["hashMatches"]:
                problems.append(f"SHA-256 mismatch for fixture: {name}")
            try:
                ET.parse(file)
                item["xmlWellFormed"] = True
            except ET.ParseError as exc:
                item["xmlWellFormed"] = False
                problems.append(f"Malformed XML {name}: {exc}")
        entries.append(item)
    stray = sorted(p.name for p in root.glob("*.xml") if p.name not in seen)
    if stray:
        problems.append("Unlisted XML fixtures: " + ", ".join(stray))
    return {
        "profile": manifest.get("profile"), "version": manifest.get("version"),
        "candidateCount": len(cases),
        "positiveCandidates": sum(c.get("expectedValid") is True for c in cases),
        "negativeCandidates": sum(c.get("expectedValid") is False for c in cases),
        "targetedRuleCandidates": sum(bool(c.get("expectedRule")) for c in cases),
        "confirmedRuleCoverage": None,
        "nativeValidationPerformed": False,
        "problems": problems, "cases": entries,
    }

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=DEFAULT_ROOT)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    result = audit(args.root)
    serialized = json.dumps(result, indent=2, ensure_ascii=False) + "\n"
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(serialized, encoding="utf-8")
    else:
        print(serialized, end="")
    raise SystemExit(1 if result["problems"] else 0)

if __name__ == "__main__":
    main()
