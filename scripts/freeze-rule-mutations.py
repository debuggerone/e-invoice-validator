#!/usr/bin/env python3
"""Freeze discovery witnesses as static XML plus pinned regression expectations."""
import argparse
import base64
import hashlib
import json
import re
from pathlib import Path

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidates", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if args.output.exists():
        raise SystemExit("Output must be a new directory; review before replacing a corpus")
    chosen = {}
    for line in args.candidates.read_text(encoding="utf-8").splitlines():
        record = json.loads(line)
        if record["outcome"] != "candidate-needs-review":
            continue
        syntax, rule = record["syntax"], record["rule_id"]
        if syntax not in {"ubl", "cii"} or not re.fullmatch(r"[A-Za-z0-9_.-]+", rule):
            raise ValueError("Invalid rule identity")
        if not re.fullmatch(r"[a-f0-9]{64}", record["sha256"]):
            raise ValueError("Invalid stylesheet digest")
        expected_source = "EN16931-" + syntax.upper() + "-validation.xslt"
        if record["source"] != expected_source:
            raise ValueError("Unexpected stylesheet")
        xml = base64.b64decode(record["mutated_xml_base64"], validate=True)
        xml_hash = hashlib.sha256(xml).hexdigest()
        key = (syntax, rule, record["sha256"])
        rank = (len(xml), xml_hash, record["fixture"], record["operation"], record["element_index"])
        if key not in chosen or rank < chosen[key][0]:
            chosen[key] = (rank, xml, record)
    if not chosen:
        raise ValueError("No discovery witnesses supplied")
    args.output.mkdir(parents=True)
    manifest = []
    for (syntax, rule, digest), (_, xml, record) in sorted(chosen.items()):
        path = f"{syntax}-{rule}-{digest}.xml"
        (args.output / path).write_bytes(xml)
        manifest.append(dict(syntax=syntax, rule_id=rule, source=record["source"],
            sha256=digest, xml_sha256=hashlib.sha256(xml).hexdigest(), path=path,
            fixture=record["fixture"], fixture_sha256=record["fixture_sha256"],
            operation=record["operation"], element_index=record["element_index"],
            expected="rule-fails", provenance="generated-witness"))
    (args.output / "manifest.json").write_text(json.dumps(manifest, indent=2)+"\n", encoding="utf-8")
    print(f"Exported {len(manifest)} static regression candidates; execution not verified")

if __name__ == "__main__":
    main()
