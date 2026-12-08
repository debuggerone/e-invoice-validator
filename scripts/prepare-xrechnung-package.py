#!/usr/bin/env python3
"""Build a CI-only portable package from the checksum-verified KoSIT release."""
import hashlib
import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

root = pathlib.Path(sys.argv[1]).resolve()
ns = {"s": "http://www.xoev.de/de/validator/framework/1/scenarios"}
source = "https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31"
artifacts = {}
for p in sorted((root / "resources").rglob("*")):
    if p.is_file():
        key = p.relative_to(root).as_posix()
        artifacts[key] = dict(path=key, sha256=hashlib.sha256(p.read_bytes()).hexdigest(),
                              source=source, license="See upstream release notices", distribution="download")

profiles = {}
signature = "resources/ubl/2.1/xsd/common/UBL-xmldsig-core-schema-2.1.xsd"
for scenario in ET.parse(root / "scenarios.xml").getroot().findall("s:scenario", ns):
    name = scenario.findtext("s:name", namespaces=ns)
    if not name.startswith("EN16931 XRechnung"):
        continue
    match = scenario.findtext("s:match", namespaces=ns)
    ids = re.findall(r"'([^']+)'", match)
    if len(ids) != 1 or not ids[0].startswith("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:"):
        raise ValueError("Unsupported scenario selector: " + name)
    schema = scenario.findtext("s:validateWithXmlSchema/s:resource/s:location", namespaces=ns)
    sheets = [x.findtext("s:resource/s:location", namespaces=ns) for x in scenario.findall("s:validateWithSchematron", ns)]
    syntax = "UblInvoice" if "UBL Invoice" in name else "UblCreditNote" if "UBL CreditNote" in name else "CrossIndustryInvoice" if "(CII)" in name else None
    if syntax is None or len(sheets) != 2 or any(k not in artifacts for k in [schema, *sheets]):
        raise ValueError("Unsupported scenario assets: " + name)
    step = dict(id="schema", type="xsd", artifact=schema, resultFormat="schema-diagnostics", onFailure="stop")
    if syntax.startswith("Ubl"):
        step.update(dependencies=[signature], preloadedSchemas=[signature], trustedInternalDtdSchemas=[signature])
    overrides = {}
    for entry in scenario.findall("s:createReport/s:customLevel", ns):
        key, level = entry.text.strip(), entry.attrib["level"]
        if key in overrides or level not in ("warning", "information", "error", "fatal"):
            raise ValueError("Invalid severity override: " + name)
        overrides[key] = level
    if name in profiles:
        raise ValueError("Duplicate XRechnung scenario: " + name)
    profiles[name] = dict(syntax=syntax, documentIdentifiers=ids,
        processIdentifiers=["urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"],
        severityOverrides=overrides, steps=[step] + [
        dict(id="rules-" + str(i), type="xslt", artifact=k, resultFormat="svrl", onFailure="continue")
        for i,k in enumerate(sheets)])
required = {"UblInvoice", "UblCreditNote", "CrossIndustryInvoice"}
registered = {profile["syntax"] for profile in profiles.values()}
if registered != required:
    raise ValueError("Incomplete XRechnung profile registration: missing " + ", ".join(sorted(required - registered)))
identities = [(profile["syntax"], identifier, process)
              for profile in profiles.values()
              for identifier in profile["documentIdentifiers"]
              for process in profile["processIdentifiers"]]
if len(identities) != len(set(identities)):
    raise ValueError("Duplicate XRechnung profile identity")
(root / "manifest.json").write_text(json.dumps(dict(schemaVersion=1, standard="xrechnung",
    version="2026-08-31", artifacts=artifacts, profiles=profiles), indent=2) + "\n")
print("Prepared", len(profiles), "XRechnung scenarios")
