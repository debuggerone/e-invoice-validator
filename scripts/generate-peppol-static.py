#!/usr/bin/env python3
"""Generate Peppol-only static witnesses; no production dependencies."""
import hashlib
import json
import pathlib
import sys
from copy import deepcopy
from lxml import etree as ET
from saxonche import PySaxonProcessor

rules, out = map(pathlib.Path, sys.argv[1:])
out.mkdir(parents=True, exist_ok=True)
SVRL = "{http://purl.oclc.org/dsdl/svrl}"
CBC = "{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}"
parser = ET.XMLParser(resolve_entities=False, no_network=True, load_dtd=False)
def sha(data):
    return hashlib.sha256(data).hexdigest()
def xml(doc):
    return ET.tostring(doc, encoding="UTF-8", xml_declaration=True)
def diagnostics(proc, executables, data):
    node = proc.parse_xml(xml_text=data.decode("utf-8"))
    result = []
    for source, executable in executables:
        executable.set_global_context_item(xdm_item=node)
        report = ET.fromstring(executable.transform_to_string(xdm_node=node).encode(), parser)
        if report.tag != SVRL + "schematron-output":
            raise ValueError("Unexpected SVRL")
        for item in report.iter(SVRL + "failed-assert"):
            rule = item.get("id")
            if not rule:
                raise ValueError("Missing assertion ID")
            flag = (item.get("flag") or item.get("role") or "fatal").lower()
            level = {"fatal":"error", "error":"error", "warning":"warning", "info":"information", "information":"information"}.get(flag)
            if level is None:
                raise ValueError("Unknown severity: " + flag)
            result.append((source, rule, level))
    return sorted(result)
def main():
    manifest, unresolved, witnesses = [], [], {}
    inventory = {}
    with PySaxonProcessor(license=False) as proc:
        compiler = proc.new_xslt30_processor()
        executables = []
        for sheet in sorted(rules.glob("*.xslt")):
            source = sheet.name
            executable = compiler.compile_stylesheet(stylesheet_file=str(sheet.resolve()))
            executables.append((source, executable))
            doc = ET.parse(str(sheet), parser)
            ids = set()
            for item in doc.iter(SVRL + "failed-assert"):
                rid = item.get("id")
                if not rid:
                    for child in item:
                        if child.tag == "{http://www.w3.org/1999/XSL/Transform}attribute" and child.get("name") == "id":
                            rid = child.text
                if rid and "{" not in rid:
                    ids.add(rid.strip())
            inventory[source] = {"sha256":sha(sheet.read_bytes()), "ids":sorted(ids)}
        if len(executables) != 2:
            raise ValueError("Expected exactly two Peppol rule layers")
        for fixture in sorted(pathlib.Path("tests/Conformance/downloads").glob("*")):
            if fixture.suffix.lower() != ".xml":
                continue
            root = ET.parse(str(fixture), parser).getroot()
            if root.tag not in ("{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice", "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote"):
                continue
            custom = root.find(CBC + "CustomizationID")
            profile = root.find(CBC + "ProfileID")
            if custom is None or profile is None:
                continue
            custom.text = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0"
            profile.text = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"
            baseline = xml(root)
            base = diagnostics(proc, executables, baseline)
            if any(level == "error" for _, _, level in base):
                print("Rejected baseline:", fixture.name, base, flush=True)
                continue
            pos = "positive-" + fixture.stem + ".xml"
            (out / pos).write_bytes(baseline)
            manifest.append({"path":pos,"sha256":sha(baseline),"expectedValid":True,"expectedDiagnostics":base,"fixture":fixture.name})
            nodes = list(root.iterdescendants())
            for idx, node in enumerate(nodes):
                if not isinstance(node.tag, str):
                    continue
                operations = ["remove", "duplicate"]
                if len(node) == 0:
                    operations += ["empty","invalid-code","zero","negative","fraction"]
                for attr in sorted(node.attrib):
                    operations += [("remove-attribute",attr),("invalid-attribute",attr)]
                for op in operations:
                    candidate = deepcopy(root)
                    target = list(candidate.iterdescendants())[idx]
                    if op == "remove": target.getparent().remove(target)
                    elif op == "duplicate": target.addnext(deepcopy(target))
                    elif isinstance(op, tuple):
                        if op[0] == "remove-attribute": del target.attrib[op[1]]
                        else: target.attrib[op[1]] = "ZZZ"
                    else: target.text = {"empty":"","invalid-code":"ZZZ","zero":"0","negative":"-1","fraction":"1.001"}[op]
                    data = xml(candidate)
                    try:
                        actual = diagnostics(proc, executables, data)
                    except Exception:
                        continue
                    for key in sorted(set(actual) - set(base)):
                        if key not in witnesses or len(data) < len(witnesses[key][0]):
                            witnesses[key] = (data, actual, fixture.name, str(op), idx)
            print("Finished", fixture.name, "unique rule witnesses", len(witnesses), flush=True)
        if not manifest or not witnesses:
            raise ValueError("No validated baseline or mutation witnesses")
        for (source, rule, level), (data, actual, fixture, op, idx) in sorted(witnesses.items()):
            path = "negative-" + sha((source+"|"+rule+"|"+level).encode())[:24] + ".xml"
            (out / path).write_bytes(data)
            reread = (out / path).read_bytes()
            if diagnostics(proc, executables, reread) != actual:
                raise ValueError("Static replay mismatch: " + path)
            manifest.append({"path":path,"sha256":sha(data),"target":{"source":source,"rule":rule,"severity":level},"expectedValid":not any(x[2]=="error" for x in actual),"expectedDiagnostics":actual,"fixture":fixture,"operation":op,"elementIndex":idx})
        for source, item in inventory.items():
            for rule in item["ids"]:
                if not any(k[:2] == (source, rule) for k in witnesses):
                    unresolved.append({"source":source,"rule":rule})
    (out / "manifest.json").write_text(json.dumps({"standard":"Peppol BIS Billing","scope":"Schematron only; XSD and independent native replay not yet verified","rules":inventory,"cases":manifest,"unresolved":unresolved},indent=2)+"\n")
    print("Static cases:",len(manifest),"unresolved:",len(unresolved),flush=True)
if __name__ == "__main__":
    main()
