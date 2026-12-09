"""Stage pinned KoSIT examples only in the private CI replay workspace."""
import argparse
import hashlib
import importlib.util
import json
from xml.etree import ElementTree as ET
from xrechnung_fixture_context import NS, ci_schema, complete
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("archive", type=Path)
parser.add_argument("directory", type=Path)
args = parser.parse_args()
data = args.archive.read_bytes()
if len(data) != 5586900 or hashlib.sha256(data).hexdigest() != "1e81ef7563e0fa04c0e0b0631318a7e0843a3c0beb57d83ef95ac0c4a095e3d7":
    raise ValueError("Unexpected KoSIT testsuite artifact")
spec = importlib.util.spec_from_file_location("kosit", Path(__file__).with_name("compare-kosit.py"))
kosit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(kosit)
args.directory.mkdir(parents=True, exist_ok=True)
official = kosit.extract_official(args.archive, args.directory)
scenarios = json.loads(Path("docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json").read_text())["scenarios"]
derived = args.directory / "scenario-derivatives"
derived.mkdir()
for path, _ in official:
    root = ET.fromstring(path.read_bytes())
    syntax = {"Invoice":"ubl-invoice", "CreditNote":"ubl-creditnote", "CrossIndustryInvoice":"cii"}[root.tag.rsplit("}",1)[-1]]
    identifier = (root.find("rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID", NS)
                  if syntax == "cii" else root.find("cbc:CustomizationID", NS))
    if identifier is None:
        continue
    base = next((sc for sc in scenarios if sc["syntax"] == syntax and identifier.text in sc["document_identifiers"]),None)
    if base is None or "#conformant#" in identifier.text or ":cvd_" in identifier.text:
        continue
    for target in scenarios:
        if target == base or target["syntax"] != syntax or target["rule_assets"] != base["rule_assets"]:
            continue
        identity = target["document_identifiers"][0]
        identifier.text = identity
        data = complete(ci_schema(), ET.tostring(root, encoding="utf-8"), ":cvd_" in identity)
        (derived/(hashlib.sha256(data).hexdigest()+".xml")).write_bytes(data)
# Originals and derivatives stay in the CI workspace. Replay accepts a derivative
# only after validating its exact identity and observing its active rule context.
