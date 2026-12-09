#!/usr/bin/env python3
"""Record CII cases where the pinned source, runtime and schema preclude a diagnostic."""
import argparse
import hashlib
import json
import zipfile
from pathlib import Path
from xml.etree import ElementTree as ET

INV = Path("docs/validation/inventories")
XS = "{http://www.w3.org/2001/XMLSchema}"
XSL = "{http://www.w3.org/1999/XSL/Transform}"
SVRL = "{http://purl.oclc.org/dsdl/svrl}"
SCH = "{http://purl.oclc.org/dsdl/schematron}"
DOCTYPE = "/rsm:CrossIndustryInvoice/rsm:ExchangedDocument/ram:TypeCode"
TRADE = "rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeSettlement/ram:ApplicableTradeTax"


def pinned(data, asset):
    if hashlib.sha256(data).hexdigest() != asset["sha256"]:
        raise ValueError(f"Unreviewed source bytes: {asset['path']}")
    return ET.fromstring(data)


def literal(node, key):
    return node.get(key) or node.findtext(XSL+"attribute[@name='"+key+"']")


def rules_in_runtime(tree):
    return {literal(assertion, "id"): (template, assertion)
            for template in tree.iter(XSL+"template")
            for assertion in template.iter(SVRL+"failed-assert")}


def generate(kosit):
    releases = []
    for version, label in (("1.3.16","xrechnung-cii-source-runtime-2026-08-31"), ("1.3.17","en16931-cii-source-runtime-1.3.17")):
        inventory = json.loads((INV/(label+".json")).read_text())
        xr = version == "1.3.16"
        original = inventory["cen_source_asset" if xr else "source_asset"]
        compiled = inventory["cen_bundled_runtime" if xr else "runtime_asset"]
        with zipfile.ZipFile(f"var/upstream/cen/en16931-cii-{version}.zip") as archive:
            source = pinned(archive.read(original["path"]), original)
            runtime = pinned((kosit/compiled["path"]).read_bytes() if xr else archive.read(compiled["path"]), compiled)
        schema = next(x for x in inventory["schema_assets"] if "ReusableAggregateBusinessInformationEntity" in x["path"])
        declarations = pinned((kosit/schema["path"]).read_bytes(), schema)
        settlement = declarations.find(XS+"complexType[@name='HeaderTradeSettlementType']/"+XS+"sequence")
        if settlement is None or any(n.tag != XS+"element" or n.get("name") == "RateApplicablePercent" for n in settlement):
            raise ValueError("HeaderTradeSettlementType needs renewed schema review")
        rules = rules_in_runtime(runtime)
        source_rows = {a.get("id"):(p,i,r,a) for p in source.findall(SCH+"pattern") for i,r in enumerate(p.findall(SCH+"rule")) for a in r.findall(SCH+"assert")}
        proofs = {}
        for rule in (("BR-AF-08","BR-AG-08") if xr else ("BR-IP-08","BR-IG-08")):
            _,_,s,a = source_rows[rule]
            t,f = rules[rule]
            if s.get("context") != t.get("match") or not s.get("context").lstrip("/").startswith(TRADE+"[") or a.get("test") != literal(f,"test") or not a.get("test").startswith("every $rate in ../ram:RateApplicablePercent/xs:decimal(.) satisfies "):
                raise ValueError(f"New amount assertion requires review: {rule}")
            proofs[rule] = {"status":"unreachable_by_schema","reason":"The context is ApplicableTradeTax. Its parent HeaderTradeSettlementType has no RateApplicablePercent child in the pinned XSD. The quantified rate sequence is empty, so every ... satisfies is true for every schema-valid invoice."}
        for rule in (("BR-AF-09","BR-AG-09") if xr else ("BR-IP-09","BR-IG-09")):
            if source_rows[rule][3].get("test","").strip() != "true()" or literal(rules[rule][1],"test").strip() != "true()":
                raise ValueError(f"New assertion requires reachability review: {rule}")
            proofs[rule] = {"status":"unreachable_as_source_failure","reason":"The original Schematron assertion and its compiled test are the literal true()."}
        generic, _ = rules["CII-DT-008"]
        for rule in ("CII-DT-010","CII-DT-011","CII-DT-012"):
            sp, index, s, _ = source_rows[rule]
            gp, earlier, broad, _ = source_rows["CII-DT-008"]
            t,_ = rules[rule]
            if sp is not gp or earlier >= index or broad.get("context") != "//ram:TypeCode" or s.get("context") != DOCTYPE:
                raise ValueError("CII rule ordering changed")
            if generic.get("match") != "//ram:TypeCode" or t.get("match") != DOCTYPE or t.get("mode") != generic.get("mode") or int(generic.get("priority")) <= int(t.get("priority")):
                raise ValueError("CII compiled rule priority changed")
            proofs[rule] = {"status":"unreachable_as_source_failure","reason":"The earlier //ram:TypeCode rule in EN16931-CII-Syntax also matches this document TypeCode. Its compiled template has higher priority in the same mode, shadowing the more specific assertion."}
        if not xr:
            # Two identical source contexts in one pattern compile into same-
            # mode templates. Only the earlier, higher-priority one can fire.
            first = source_rows['CII-SR-035']
            first_template,_ = rules['CII-SR-035']
            for rule in ('CII-SR-039','CII-SR-040','CII-SR-041','CII-SR-042','CII-SR-043','CII-SR-044'):
                pattern,index,source_rule,_=source_rows[rule]
                template,_=rules[rule]
                if pattern is not first[0] or first[1]>=index or source_rule.get('context')!=first[2].get('context') or template.get('match')!=first_template.get('match') or template.get('mode')!=first_template.get('mode') or int(first_template.get('priority'))<=int(template.get('priority')):
                    raise ValueError('CII line-note rule ordering changed: '+rule)
                proofs[rule]={'status':'unreachable_as_source_failure','reason':'The same source pattern contains an earlier rule with exactly the same line-document context. In the pinned compiled stylesheet that earlier template has higher priority in the same mode, so this assertion is shadowed for every document.'}
        releases.append({"edition":"xrechnung" if xr else "en16931","source":original,"runtime":compiled,"schema":schema,"rules":proofs})
    (INV/"cii-pinned-rule-reachability.json").write_text(json.dumps(releases,indent=2)+"\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("kosit",type=Path)
    generate(parser.parse_args().kosit)
