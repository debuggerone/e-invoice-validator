#!/usr/bin/env python3
"""Summarize a provisional inventory per profile; never infer verified coverage."""
import argparse
import json
from pathlib import Path

ISSUES = {
 21:"Peppol BIS Billing",22:"ZUGFeRD MINIMUM",23:"ZUGFeRD BASIC WL",
 24:"ZUGFeRD BASIC",25:"ZUGFeRD COMFORT",26:"ZUGFeRD EXTENDED",
 27:"EN16931 UBL Invoice",28:"EN16931 UBL CreditNote",29:"EN16931 CII",
 30:"XRechnung UBL Invoice",31:"XRechnung UBL CreditNote",
 32:"XRechnung CII",33:"Remaining rulebooks"
}
def summarize(data):
    manifests=data.get("fixture_manifests", [])
    aliases = {21:("peppol",),22:("minimum",),23:("basic wl","basicwl"),24:("basic",),25:("comfort","en16931 cii comfort"),26:("extended",),27:("en16931 ubl invoice",),28:("en16931 ubl creditnote","en16931 ubl credit note"),29:("en16931 cii",),30:("xrechnung ubl invoice",),31:("xrechnung ubl creditnote","xrechnung ubl credit note"),32:("xrechnung cii",),33:()}
    def normalize(value):
        return " ".join(str(value or "").lower().replace("-"," ").replace("_"," ").split())
    rows=[]
    normalized_aliases = {number: {normalize(alias) for alias in values} for number, values in aliases.items()}
    for number, profile in ISSUES.items():
        matches=[m for m in manifests if normalize(m.get("profile")) in normalized_aliases[number] and m.get("profile")]
        rows.append({"issue":number,"profile":profile,"discovered_manifests":[m["path"] for m in matches],
                     "discovered_cases":sum(m.get("cases",0) for m in matches),
                     "verified_covered_rules":None,"total_applicable_rules":None,
                     "remaining_rules":None,"status":"unverified"})
    assigned = {path for row in rows for path in row["discovered_manifests"]}
    return {"status":"provisional_unverified","issues":rows,
            "unassigned_manifests":[m.get("path") for m in manifests if m.get("path") not in assigned],
            "note":"Manifest discovery is heuristic; no absent or covered rule can be inferred from these counts."}
def main():
    p=argparse.ArgumentParser()
    p.add_argument("--inventory",type=Path,required=True)
    p.add_argument("--output",type=Path,required=True)
    a=p.parse_args()
    a.output.write_text(json.dumps(summarize(json.loads(a.inventory.read_text(encoding="utf-8"))),indent=2)+"\n",encoding="utf-8")
if __name__=="__main__":
    main()
