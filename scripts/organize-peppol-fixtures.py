#!/usr/bin/env python3
"""One-time migration of Peppol fixture batches to rule-based directories."""
import json
import re
import shutil
from pathlib import Path

ROOT = Path("tests/Conformance/generated/peppol-bis-billing")

def category(rule):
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
    batches = sorted(p for p in ROOT.iterdir() if p.is_dir() and re.fullmatch(r"manual-batch-\d+", p.name))
    if not batches:
        print("No legacy batch folders remain")
        return
    moves = {}
    manifests = {}
    for batch in batches:
        manifest_path = batch / "manifest.json"
        data = json.loads(manifest_path.read_text()) if manifest_path.exists() else None
        if data is not None:
            manifests[batch.name] = data
        for source in sorted(batch.glob("*.xml")):
            rule = source.stem
            dest = ROOT / "rules" / category(rule) / rule / (batch.name + "--" + source.name)
            if dest.exists():
                raise FileExistsError(dest)
            moves[source.relative_to(ROOT).as_posix()] = dest.relative_to(ROOT).as_posix()
    if len(set(moves.values())) != len(moves):
        raise ValueError("Destination collision")
    root_manifest_path = ROOT / "manifest.json"
    root_manifest = json.loads(root_manifest_path.read_text())
    for case in root_manifest.get("cases", []):
        if case.get("path") in moves:
            case["path"] = moves[case["path"]]
    for batch, data in manifests.items():
        for case in data.get("cases", []):
            old = batch + "/" + case["path"]
            if old not in moves:
                raise FileNotFoundError(old)
            case["path"] = "../../" + moves[old]
        if data.get("baseline", "").startswith("../"):
            data["baseline"] = "../../" + data["baseline"][3:]
    for old, new in moves.items():
        target = ROOT / new
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.move(str(ROOT / old), str(target))
    for batch, data in manifests.items():
        target = ROOT / "metadata" / "legacy-manifests" / (batch + ".json")
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n")
    root_manifest_path.write_text(json.dumps(root_manifest, indent=2, ensure_ascii=False) + "\n")
    for batch in batches:
        manifest = batch / "manifest.json"
        if manifest.exists():
            manifest.unlink()
        batch.rmdir()
    assert all((ROOT / p).is_file() for p in moves.values())
    print(f"Moved {len(moves)} XML files from {len(batches)} batches")

if __name__ == "__main__":
    main()
