#!/usr/bin/env python3
"""Offline rule-ID and fixture inventory. No CI calls, no external network.

Usage: python3 tools/coverage/inventory_rules.py --root . --output coverage-inventory.json
This inventory is provisional: file/ID occurrence != applicable rule or verified coverage.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path
from xml.etree import ElementTree as ET

RULE_RE = re.compile(r"\b(?:BR|BT|PEPPOL|UBL|CII|FX|DE|XR|R)[-_][A-Z0-9][A-Z0-9_.-]*\b", re.I)
SKIP = {".git", "node_modules", "bin", "obj", ".venv", "vendor", "var"}
SUFFIXES = {".sch", ".xslt", ".xsl", ".xml", ".json", ".xsd"}
def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()
def scan(root):
    sources, fixtures, failures = [], [], []
    for p in sorted(root.rglob("*")):
        if not p.is_file() or any(part in SKIP for part in p.relative_to(root).parts):
            continue
        rel = p.relative_to(root).as_posix()
        if p.suffix.lower() not in SUFFIXES:
            continue
        try:
            raw = p.read_bytes()
            if len(raw) > 8_000_000:
                continue
            text = raw.decode("utf-8-sig")
            ids = set(RULE_RE.findall(text))
            if p.suffix.lower() in {".sch", ".xsl", ".xslt"}:
                try:
                    tree = ET.fromstring(raw)
                    for node in tree.iter():
                        if node.tag.rsplit("}", 1)[-1] in {"assert", "report"} and node.get("id"):
                            ids.add(node.get("id"))
                except ET.ParseError as exc:
                    failures.append({"file": rel, "error": str(exc)})
            if ids and ("rule" in rel.lower() or p.suffix.lower() in {".sch", ".xsl", ".xslt"}):
                sources.append({"path": rel, "sha256": digest(p), "candidate_rule_ids": sorted(ids)})
            if p.suffix.lower() == ".json" and "manifest" in p.name.lower():
                try:
                    manifest = json.loads(text)
                    if isinstance(manifest, dict) and isinstance(manifest.get("fixtures"), list):
                        fixtures.append({"path": rel, "sha256": digest(p), "profile": manifest.get("profile"), "cases": len(manifest["fixtures"]), "claimed_rule_ids": sorted({rid for case in manifest["fixtures"] if isinstance(case, dict) for rid in case.get("ruleIds", []) if isinstance(rid, str)})})
                except (ValueError, TypeError):
                    pass
        except (UnicodeError, OSError) as exc:
            failures.append({"file": rel, "error": str(exc)})
    all_ids = sorted({rid for source in sources for rid in source["candidate_rule_ids"]})
    return {"status": "provisional_unverified", "candidate_unique_rule_ids": len(all_ids), "candidate_rule_ids": all_ids, "rule_sources": sources, "fixture_manifests": fixtures, "scan_errors": failures, "limitations": ["Candidate IDs include text occurrences and may not be applicable assertions.", "No native validation or severity confirmation.", "No rule is counted as verified covered.", "Missing external/pinned assets cannot be inferred from this scan."]}
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", type=Path, default=Path("."))
    ap.add_argument("--output", type=Path, default=Path("coverage-inventory.json"))
    args = ap.parse_args()
    args.output.write_text(json.dumps(scan(args.root.resolve()), indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
if __name__ == "__main__":
    main()
