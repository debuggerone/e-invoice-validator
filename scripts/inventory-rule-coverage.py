#!/usr/bin/env python3
"""Inventory assertion IDs from actual verified rule packages, never infer test success."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

SVRL = "{http://purl.oclc.org/dsdl/svrl}"
SCH = "{http://purl.oclc.org/dsdl/schematron}"
XSL = "{http://www.w3.org/1999/XSL/Transform}"

def inventory(path):
    root = ET.parse(path).getroot()
    ids = set()
    unresolved = 0
    for el in root.iter():
        if el.tag not in (SCH+"assert", SCH+"report", SVRL+"failed-assert", SVRL+"successful-report"):
            continue
        ident = el.get("id")
        if not ident:
            for child in el.findall(XSL+"attribute"):
                if child.get("name") == "id" and len(child) == 0 and not child.get("select"):
                    ident = (child.text or "").strip()
        if ident and "{" not in ident and "}" not in ident:
            ids.add(ident)
        elif el.tag in (SVRL+"successful-report", SCH+"report") and not any(child.get("name")=="id" for child in el.findall(XSL+"attribute")):
            # Some official FeRD stylesheets emit informational reports without IDs.
            # A dynamic ID is still unresolved and must not be silently discarded.
            continue
        else:
            unresolved += 1
    if not ids or unresolved:
        raise ValueError(f"Incomplete rule inventory: {path}: {len(ids)} IDs, {unresolved} unresolved assertions")
    return sorted(ids)

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--extracted", type=Path)
    ap.add_argument("--peppol", type=Path)
    ap.add_argument("--zugferd", type=Path)
    ap.add_argument("--output", required=True, type=Path)
    ap.add_argument("--evidence", type=Path, help="JSONL of confirmed targeted negative cases")
    ap.add_argument("--gaps-output", type=Path, help="CSV of rules without targeted evidence")
    ap.add_argument("--require-complete", action="store_true", help="Fail when any rule lacks targeted evidence")
    args = ap.parse_args()
    rows = []
    def add(standard, version, profile, syntax, root, rel):
        path = root / rel
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        for ident in inventory(path):
            rows.append((standard,version,profile,syntax,str(rel),digest,ident,"not-assessed"))
    def package(root, expected):
        manifest = json.loads((root/"manifest.json").read_text())
        if manifest["standard"] != expected:
            raise ValueError("Unexpected standard")
        if not manifest["profiles"]:
            raise ValueError("Missing profiles")
        if expected == "zugferd" and len(manifest["profiles"]) != 5:
            raise ValueError("Expected five ZUGFeRD profiles")
        for name, profile in manifest["profiles"].items():
            sheets = [step for step in profile["steps"] if step["type"] == "xslt"]
            if not sheets:
                raise ValueError("Missing stylesheet for " + name)
            for step in sheets:
                asset = manifest["artifacts"][step["artifact"]]
                path = root / asset["path"]
                if hashlib.sha256(path.read_bytes()).hexdigest().lower() != asset["sha256"].lower():
                    raise ValueError("Asset hash mismatch: " + str(path))
                add(expected,manifest["version"],name,profile["syntax"],root,asset["path"])
    if args.extracted:
        for syntax in ("ubl","cii"):
            folder = f"en16931-{syntax}-1.3.17"
            add("EN16931","1.3.17",syntax,syntax,args.extracted/folder,f"xslt/EN16931-{syntax.upper()}-validation.xslt")
        package(args.extracted/"xrechnung-3.0.2-validator-configuration-2026-08-31","xrechnung")
    if args.peppol:
        if (args.peppol/"manifest.json").is_file():
            package(args.peppol,"peppol")
        else:
            for syntax in ("UblInvoice","UblCreditNote"):
                for rel in ("CEN-EN16931-UBL.sch","PEPPOL-EN16931-UBL.sch"):
                    add("peppol","38d693d71d28d813781323a6ca97324edcc4d239",syntax,syntax,args.peppol,rel)
    if args.zugferd:
        package(args.zugferd,"zugferd")
    if args.evidence:
        evidence = set()
        for line in args.evidence.read_text(encoding="utf-8").splitlines():
            event = json.loads(line)
            if event["outcome"] == "expected-negative-confirmed":
                # Coverage belongs to one profile and one asset path, not every
                # profile sharing its syntax or a same-named stylesheet.
                evidence.add((event["standard"], event["version"], event["profile"], event["syntax"], event["source"], event["sha256"], event["rule_id"]))
        known = {(r[0], r[1], r[2], r[3], r[4], r[5], r[6]) for r in rows}
        if evidence - known:
            raise ValueError("Evidence does not match current rule inventory")
        rows = [r[:-1] + ("targeted-negative-confirmed",) if (r[0], r[1], r[2], r[3], r[4], r[5], r[6]) in evidence else r for r in rows]
    if not rows:
        raise ValueError("No rule assets selected")
    args.output.parent.mkdir(parents=True,exist_ok=True)
    with args.output.open("w",encoding="utf-8",newline="") as out:
        writer = csv.writer(out)
        writer.writerow(("standard","version","profile","syntax","source","sha256","rule_id","ci_coverage"))
        writer.writerows(sorted(set(rows)))
    gaps = sorted({r for r in rows if r[-1] != "targeted-negative-confirmed"})
    if args.gaps_output:
        if args.gaps_output.resolve() == args.output.resolve():
            raise ValueError("Gap output must differ from inventory output")
        args.gaps_output.parent.mkdir(parents=True, exist_ok=True)
        with args.gaps_output.open("w", encoding="utf-8", newline="") as out:
            writer = csv.writer(out)
            writer.writerow(("standard","version","profile","syntax","source","sha256","rule_id","ci_coverage"))
            writer.writerows(gaps)
    total = len(set(rows))
    print(f"Inventoried {total} profile/source/rule combinations; {total-len(gaps)} targeted negative confirmations; {len(gaps)} gaps")
    if args.require_complete and gaps:
        raise SystemExit(1)

if __name__ == "__main__":
    main()
