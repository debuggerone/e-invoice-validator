#!/usr/bin/env python3
"""Compare native and official XRechnung decisions and all emitted business-rule diagnostics."""
import collections
import json
import pathlib
import subprocess
import sys
import zipfile
import xml.etree.ElementTree as ET

REP = "{http://www.xoev.de/de/validator/varl/1}"
SC = "{http://www.xoev.de/de/validator/framework/1/scenarios}"
CBC = "{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}"
RAM = "{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}"
XR = "urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0"
PROCESS = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"

def severity(level):
    level = {"fatal": "error", "warn": "warning", "info": "information"}.get(level, level)
    if level not in ("error", "warning", "information"):
        raise ValueError("Unknown severity: " + str(level))
    return level

def reference(report):
    root = ET.parse(report).getroot()
    if root.tag != REP + "report":
        raise ValueError("Unexpected KoSIT report")
    matched = root.find(REP + "scenarioMatched")
    assessment = root.find(REP + "assessment")
    if matched is None or assessment is None:
        raise ValueError("Missing reference scenario or assessment")
    scenario = matched.find(SC + "scenario")
    if scenario is None or "fallback" in scenario.findtext(SC + "name", "").lower():
        raise ValueError("Unexpected reference scenario")
    accept, reject = (assessment.find(REP + t) is not None for t in ("accept", "reject"))
    if accept == reject:
        raise ValueError("Ambiguous reference decision")
    overrides = {}
    for entry in scenario.iter(SC + "customLevel"):
        for rule in (entry.text or "").split():
            overrides[rule] = severity(entry.attrib["level"])
    counts = collections.Counter()
    for step in matched.iter(REP + "validationStepResult"):
        if step.get("id") in ("val-xml", "val-xsd"):
            if step.get("valid") != "true":
                raise ValueError("Fixture did not pass reference XML/XSD stage")
            continue
        for msg in step.iter(REP + "message"):
            rule = msg.attrib["code"]
            if rule == "PROCESSING_ERROR":
                raise ValueError("Reference execution failed")
            counts[rule, overrides.get(rule, severity(msg.attrib["level"]))] += 1
    return accept, counts

def rows(counter):
    return [{"rule": rule, "severity": level, "count": count}
            for (rule, level), count in sorted(counter.items())]

def fixtures(out):
    base = pathlib.Path("tests/Conformance/downloads")
    for name in ("BIS3_Invoice_positive.XML", "BIS3_Invoice_negativ.XML",
                 "ubl-tc434-creditnote1.xml", "CII_example1.xml"):
        for mutation in ("baseline", "currency"):
            root = ET.parse(base / name).getroot()
            if name.startswith("CII"):
                for node in root.iter(RAM + "GuidelineSpecifiedDocumentContextParameter"):
                    node.find(RAM + "ID").text = XR
                context = next(node for node in root if node.tag.endswith("}ExchangedDocumentContext"))
                process = context.find(RAM + "BusinessProcessSpecifiedDocumentContextParameter")
                if process is None:
                    process = ET.Element(RAM + "BusinessProcessSpecifiedDocumentContextParameter")
                    context.insert(0, process)
                    ET.SubElement(process, RAM + "ID")
                process.find(RAM + "ID").text = PROCESS
                currency = next(root.iter(RAM + "InvoiceCurrencyCode"))
            else:
                for tag, value in (("CustomizationID", XR), ("ProfileID", PROCESS)):
                    node = root.find(CBC + tag)
                    if node is None:
                        node = ET.Element(CBC + tag)
                        root.insert(0 if tag == "CustomizationID" else 1, node)
                    node.text = value
                currency = root.find(CBC + "DocumentCurrencyCode")
            if mutation == "currency":
                currency.text = "ZZZ"
            path = out / (pathlib.Path(name).stem + "-" + mutation + ".xml")
            ET.ElementTree(root).write(path, encoding="utf-8", xml_declaration=True)
            yield path

def main():
    jar, config, out, suite = map(lambda p: pathlib.Path(p).resolve(), sys.argv[1:])
    out.mkdir(parents=True, exist_ok=True)
    subprocess.run(["dotnet", "build", "tests/Smoke"], check=True)
    summary = []
    official = []
    with zipfile.ZipFile(suite) as archive:
        for entry in archive.infolist():
            parts = pathlib.PurePosixPath(entry.filename).parts
            if not parts or parts[0] != "instances" or pathlib.PurePosixPath(entry.filename).suffix.lower() != ".xml":
                continue
            if entry.file_size > 40_000_000:
                raise ValueError("Oversized fixture")
            with archive.open(entry) as stream:
                data = stream.read()
            try:
                root = ET.fromstring(data)
            except ET.ParseError:
                continue
            if root.tag not in ("{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice",
                                "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote",
                                "{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}CrossIndustryInvoice"):
                continue
            target = out / ("official-%04d.xml" % len(official))
            target.write_bytes(data)
            official.append((target, entry.filename))
    if not official:
        raise ValueError("No official invoice fixtures found")
    (out/"official-inventory.json").write_text(json.dumps({p.name: name for p, name in official}, indent=2))
    for fixture in list(fixtures(out)) + [p for p, _ in official]:
        item = {"fixture": fixture.name}
        try:
            proc = subprocess.run(["java", "-jar", str(jar), "-s", str(config/"scenarios.xml"),
                "-r", str(config), "-o", str(out), str(fixture)], capture_output=True, text=True, timeout=90)
            (out/(fixture.stem+".kosit.log")).write_text(proc.stdout + proc.stderr)
            if proc.returncode not in (0, 1):
                raise ValueError("Reference exit code " + str(proc.returncode))
            valid, expected = reference(out/(fixture.stem+"-report.xml"))
            if valid != (proc.returncode == 0):
                raise ValueError("Reference exit code disagrees with report")
            native = subprocess.run(["dotnet", "run", "--no-build", "--project", "tests/Smoke",
                "--", "--compare-xrechnung", str(config), str(fixture)],
                capture_output=True, text=True, timeout=90)
            (out/(fixture.stem+".native.log")).write_text(native.stderr)
            (out/(fixture.stem+".native.json")).write_text(native.stdout)
            native.check_returncode()
            result = json.loads(native.stdout)
            if not result["complete"]:
                raise ValueError("Native validation incomplete: " + json.dumps(result["issues"], sort_keys=True))
            actual = collections.Counter((i["rule"] or "UNSPECIFIC", severity(i["severity"]))
                                         for i in result["issues"] if i["stage"] == "schematron")
            item.update(referenceValid=valid, nativeValid=result["valid"],
                reference=rows(expected), native=rows(actual),
                missing=rows(expected-actual), extra=rows(actual-expected),
                match=valid == result["valid"] and expected == actual)
        except (ValueError, OSError, KeyError, subprocess.SubprocessError, ET.ParseError) as exc:
            item.update(match=False, error=str(exc))
        summary.append(item)
        print(f"{fixture.name}: {'match' if item['match'] else 'mismatch'}")
        if not item["match"]:
            if "error" in item:
                print(f"  execution error: {item['error']}")
            else:
                print(f"  decision: reference={item['referenceValid']}, native={item['nativeValid']}")
                print("  missing: " + json.dumps(item["missing"], sort_keys=True))
                print("  extra: " + json.dumps(item["extra"], sort_keys=True))
    (out/"comparison.json").write_text(json.dumps(summary, indent=2) + "\n")
    if not summary or not all(item["match"] for item in summary):
        sys.exit(1)

if __name__ == "__main__":
    main()
