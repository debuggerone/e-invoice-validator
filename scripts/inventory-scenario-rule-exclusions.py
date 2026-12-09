#!/usr/bin/env python3
"""Materialize source-backed negative reachability and selector exclusions by scenario."""
import argparse
import hashlib
import json
import re
from collections import defaultdict
from pathlib import Path
from xml.etree import ElementTree as ET

inventory = Path("docs/validation/inventories")
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("kosit_root", type=Path)
args = parser.parse_args()
xsl = "{http://www.w3.org/1999/XSL/Transform}"
svrl = "{http://purl.oclc.org/dsdl/svrl}"
cius = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0"
guard_identities = {
    "isExtension": cius + "#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0",
    "isCVD": cius + "#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9",
}
# The two reviewed stylesheets bind each guard to equality with the full document identifier.
reviewed = {"ec54f662803a87f527ec606d1320bc404f1657a848af6a76f37f32905e4aac40",
            "e32d831668facbbd5136cc0119bf1dd6f92ac20738aa3b3f021586f5a305c738"}

def load(name):
    return json.loads((inventory / name).read_bytes())

def digest(data):
    return hashlib.sha256(data).hexdigest()

def requires_guard(match, guard):
    expr = re.sub(r"\s+", "", match)
    forms = ("[$" + guard + "]", "[@schemeIDand$" + guard + "]")
    if re.fullmatch(r"\([^()]+\)\[" + re.escape("$" + guard) + r"\]", expr):
        return True
    return all(any(form in branch for form in forms) for branch in expr.split("|"))

def source_reason(reason, status, sources):
    return {"status": status, "reason": reason, "source_sha256": sorted(set(sources))}

def syntax_exclusions(rows):
    by_id = defaultdict(list)
    for row in rows:
        by_id[row["id"]].append(row)
    result = {}
    for rid, occurrences in by_id.items():
        if all(r.get("selected_for_profile") is False for r in occurrences):
            sources = [o["source_sha256"] for r in occurrences for o in r["occurrences"]]
            if sources:
                result[rid] = source_reason("Every recorded source occurrence selects the other document root.",
                                            "not_applicable_to_syntax", sources)
    return result

def xrechnung_exclusions(scenario, folder):
    syntax = scenario["syntax"]
    identity, = scenario["document_identifiers"]
    asset = scenario["rule_assets"][-1]
    raw = (args.kosit_root / asset["path"]).read_bytes()
    if digest(raw) != asset["sha256"] or asset["sha256"] not in reviewed:
        raise ValueError("The XRechnung selector expressions need review for this new stylesheet.")
    tree = ET.fromstring(raw)
    occurrences = defaultdict(list)
    for template in tree.iter(xsl + "template"):
        for finding in template.iter():
            if finding.tag in (svrl + "failed-assert", svrl + "successful-report") and finding.get("id"):
                occurrences[finding.get("id")].append(template.get("match", ""))
    scope = load("xrechnung-" + folder + "-applicability-2026-08-31.json")
    result = syntax_exclusions(scope["rule_ids"])
    source = load(scenario["standard_inventory"])
    cen_ids = {row["id"] for row in source["cen_rule_ids"]}
    for rid, contexts in occurrences.items():
        if rid in cen_ids:
            continue
        for guard, required in guard_identities.items():
            if identity != required and all(requires_guard(c, guard) for c in contexts):
                result[rid] = source_reason(
                    f"All assertion contexts require the stylesheet variable {guard}, which selects {required}.",
                    "not_applicable_to_profile", [asset["sha256"]])
                result[rid]["context_sha256"] = sorted({digest(c.encode()) for c in contexts})
    for row in source["cen_rule_ids"]:
        if row["id"] not in occurrences and row["source"] and row["runtime"] and all(
                item["constant_true"] for item in row["source"] + row["runtime"]):
            result[row["id"]] = source_reason("Every source and compiled occurrence has an unconditional true assertion.",
                "unreachable_as_source_failure", [source["cen_source_asset"]["sha256"], source["cen_bundled_runtime"]["sha256"]])
    return result

profiles = {}
for scenario in load("xrechnung-all-scenarios-2026-08-31.json")["scenarios"]:
    folder = re.sub("[^a-z0-9]+", "-", scenario["name"].lower()).strip("-")
    profiles[folder] = xrechnung_exclusions(scenario, folder)

peppol = load("peppol-bis-billing-3.0.22.json")
assertions = defaultdict(list)
for item in peppol["assertions"]:
    if item.get("id"):
        assertions[item["id"]].append(item)
for syntax in ("invoice", "creditnote"):
    folder = "peppol-bis-billing-" + syntax
    result = syntax_exclusions(load(folder + "-applicability-3.0.22.json")["rule_ids"])
    for rid, rows in assertions.items():
        if all(r["kind"] == "assert" and r.get("constant_true") for r in rows):
            result[rid] = source_reason("Every occurrence in the pinned Schematron inputs compiled by the Peppol package is an unconditional true assertion.",
                                        "unreachable_as_source_failure", [r["source_sha256"] for r in rows])
    if syntax == "invoice":
        for assertion in assertions["DK-R-016"]:
            if assertion["source_sha256"] != "f637444fab75a6da7e5004f94a6de8e71383ef5658dafe6c68925103b17ea148":
                raise ValueError("Review DK-R-016 before updating its release pin.")
            result["DK-R-016"] = source_reason(
                "The negative condition requires an absolute CreditNote document root. A type code inside an Invoice cannot satisfy this condition.",
                "unreachable_as_source_failure", [assertion["source_sha256"]])
    profiles[folder] = result

for name in ("ubl-cr-static-candidates.json", "cii-structural-static-candidates.json"):
    for group in load(name)["profiles"]:
        for row in group["rules"]:
            if row["status"] == "negative_unreachable":
                profiles.setdefault(group["profile"], {})[row["id"]] = source_reason(
                    row["reason"], "unreachable_as_source_failure", [row["source_sha256"]])

for edition in load("cii-pinned-rule-reachability.json"):
    folders = ["en16931-cii"] if edition["edition"] == "en16931" else [
        re.sub("[^a-z0-9]+", "-", s["name"].lower()).strip("-")
        for s in load("xrechnung-all-scenarios-2026-08-31.json")["scenarios"] if s["syntax"] == "cii"]
    for folder in folders:
        for rule, proof in edition["rules"].items():
            profiles.setdefault(folder, {})[rule] = source_reason(
                proof["reason"], proof["status"], [edition[key]["sha256"] for key in ("source","runtime","schema")])

(inventory / "scenario-rule-exclusions.json").write_text(json.dumps(profiles, sort_keys=True, indent=2) + "\n")
