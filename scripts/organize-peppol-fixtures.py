#!/usr/bin/env python3
"""Move Peppol manual batches into rule-family folders without losing fixture identity.

Run from repository root: python3 scripts/organize-peppol-fixtures.py
Review the diff and run the conformance suite before merging.
"""
import json
import re
import shutil
from pathlib import Path

ROOT = Path("tests/Conformance/generated/peppol-bis-billing")
LEGACY = re.compile(r"manual-batch-\\d+$")

def family(rule):
    if rule.startswith("UBL-"):
        return "ubl-" + rule.split("-")[1].lower()
    if rule.startswith("PEPPOL-"):
        return "peppol"
    if rule.startswith("BR-"):
        return "en16931-br"
    if rule.startswith("SE-"):
        return "country-specific"
    return "other-rules"

def main():
    batches = sorted(p for p in ROOT.iterdir() if p.is_dir() and LEGACY.fullmatch(p.name))
    if not batches:
        print("No legacy batch folders remain.")
        return
    mapping = {}
    for batch in batches:
        data = json.loads((batch / "manifest.json").read_text(encoding="utf-8"))
        for case in data["cases"]:
            old = batch / case["path"]
            if not old.is_file():
                raise FileNotFoundError(old)
            rule = case.get("targetRule") or old.stem
            dest = ROOT / "rules" / family(rule) / rule / (batch.name + "--" + old.name)
            if dest.exists():
                raise FileExistsError(dest)
            mapping[old.relative_to(ROOT).as_posix()] = dest.relative_to(ROOT).as_posix()
    # Validate all paths and collisions before any writes.
    if len(set(mapping.values())) != len(mapping):
        raise ValueError("Destination collision")
    for batch in batches:
        data = json.loads((batch / "manifest.json").read_text(encoding="utf-8"))
        for case in data["cases"]:
            case["path"] = "../../" + mapping[batch.name + "/" + case["path"]]
        data["baseline"] = "../../positive-BIS3_Invoice_positive.xml"
        dest = ROOT / "metadata" / "legacy-manifests" / (batch.name + ".json")
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\\n", encoding="utf-8")
    for source, target in mapping.items():
        dest = ROOT / target
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.move(str(ROOT / source), str(dest))
    top = ROOT / "manifest.json"
    if top.exists():
        raw = top.read_text(encoding="utf-8")
        for old, new in mapping.items():
            raw = raw.replace(old, new)
        top.write_text(raw, encoding="utf-8")
    for batch in batches:
        (batch / "manifest.json").unlink()
        batch.rmdir()
    print(f"Moved {len(mapping)} XML files from {len(batches)} batch folders.")

if __name__ == "__main__":
    main()
