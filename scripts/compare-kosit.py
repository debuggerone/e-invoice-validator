#!/usr/bin/env python3
"""Compare native and official XRechnung decisions and all emitted business-rule diagnostics."""
import collections
import hashlib
from reference_discrepancies import classify
from reference_locations import compare_details
import json
import pathlib
import subprocess
import tempfile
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
    if scenario is None:
        raise ValueError("Unexpected reference scenario")
    accept, reject = (assessment.find(REP + t) is not None for t in ("accept", "reject"))
    if accept == reject:
        raise ValueError("Ambiguous reference decision")
    overrides = {}
    for entry in scenario.iter(SC + "customLevel"):
        for rule in (entry.text or "").split():
            overrides[rule] = severity(entry.attrib["level"])
    counts = collections.Counter()
    stages = {}
    for step in matched.iter(REP + "validationStepResult"):
        if step.get("id") in ("val-xml", "val-xsd"):
            state = step.get("valid")
            if state not in ("true", "false"):
                raise ValueError("Missing reference XML/XSD stage verdict")
            stages[step.get("id")] = state == "true"
            continue
        for msg in step.iter(REP + "message"):
            rule = msg.attrib["code"]
            if rule == "PROCESSING_ERROR":
                raise ValueError("Reference execution failed")
            counts[rule, overrides.get(rule, severity(msg.attrib["level"]))] += 1
    return accept, counts, stages

def rows(counter):
    return [{"rule": rule, "severity": level, "count": count}
            for (rule, level), count in sorted(counter.items())]

def fixtures(out):
    base = pathlib.Path("var/ci/cen-fixtures")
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

def reference_batch(jar, config, out, paths):
    """Validate each distinct byte sequence afresh in one KoSIT JVM.

    KoSIT 1.6.3 accepts multiple files and returns the number rejected. Its
    results are keyed by input name, so use hash names in an isolated directory.
    https://github.com/itplr-kosit/validator/blob/v1.6.3/src/main/java/de/kosit/validationtool/cmd/Validator.java
    """
    out.mkdir(parents=True, exist_ok=True)
    unique = {}
    for path in paths:
        data = path.read_bytes()
        digest = hashlib.sha256(data).hexdigest()
        if digest in unique and unique[digest] != data:
            raise ValueError('Fixture hash collision')
        unique[digest] = data
    if not unique:
        raise ValueError('Empty KoSIT batch')
    # Exit codes are counts in 1.6.3. Keep them below OS exit-code limits.
    results = {}
    with tempfile.TemporaryDirectory(prefix='kosit-batch-', dir=out) as directory:
        directory = pathlib.Path(directory).resolve()
        for start in range(0, len(unique), 200):
            group = list(unique.items())[start:start + 200]
            inputs = []
            for digest, data in group:
                input_path = directory / (digest + '.xml')
                input_path.write_bytes(data)
                inputs.append(input_path)
            proc = subprocess.run(['java', '-jar', str(jar), '-s', str(config/'scenarios.xml'),
                '-r', str(config), '-o', str(directory), *map(str, inputs)],
                capture_output=True, text=True, timeout=1800)
            (out / ('kosit-batch-%04d.log' % (start // 200))).write_text(proc.stdout + proc.stderr, encoding='utf-8')
            failed = 0
            for digest, _ in group:
                report_path = directory / (digest + '-report.xml')
                valid, diagnostics, stages = reference(report_path)
                failed += not valid
                destination = out / (digest + '-report.xml')
                destination.write_bytes(report_path.read_bytes())
                results[digest] = (valid, diagnostics, stages, destination)
            if proc.returncode != failed:
                raise ValueError('KoSIT batch exit code disagrees with per-fixture reports: '
                                 + str(proc.returncode) + ' versus ' + str(failed))
    return results

def extract_official(suite, out):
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
    return official

def main():
    single = len(sys.argv) == 6 and sys.argv[4] == "--single"
    jar, config, out = (pathlib.Path(p).resolve() for p in sys.argv[1:4])
    out.mkdir(parents=True, exist_ok=True)
    summary = []
    if single:
        official = []
        all_fixtures = [pathlib.Path(sys.argv[5]).resolve()]
    else:
        subprocess.run(["dotnet", "build", "tests/Smoke"], check=True)
        official = extract_official(pathlib.Path(sys.argv[4]).resolve(), out)
        regressions = sorted(pathlib.Path("tests/Conformance/differential").glob("*.xml"))
        all_fixtures = list(fixtures(out)) + [p for p, _ in official] + [p.resolve() for p in regressions]
    inputs = out / 'native-batch-input.json'
    outputs = out / 'native-batch-output.json'
    inputs.write_text(json.dumps([str(path) for path in all_fixtures]), encoding='utf-8')
    batch_error = None
    native_by_path = {}
    try:
        native = subprocess.run(['dotnet', 'run', '--no-build', '--project', 'tests/Smoke', '--',
            '--compare-xrechnung-batch', str(config), str(inputs), str(outputs)],
            capture_output=True, text=True, timeout=1800)
        (out/'native-batch.log').write_text(native.stdout + native.stderr, encoding='utf-8')
        native.check_returncode()
        batch_rows = json.loads(outputs.read_text(encoding='utf-8'))
        native_by_path = {row['path']: row for row in batch_rows}
        if len(native_by_path) != len(all_fixtures) or set(native_by_path) != {str(p) for p in all_fixtures}:
            raise ValueError('Native batch omitted or duplicated fixtures')
    except (ValueError, OSError, KeyError, subprocess.SubprocessError) as exc:
        batch_error = str(exc)
    reference_results = reference_batch(jar, config, out, all_fixtures)
    upstream = {path: name for path, name in official}
    if not single:
        upstream.update({p.resolve(): 'Reviewed synthetic regression' for p in regressions})
    for fixture in all_fixtures:
        item = {"fixture": fixture.name, "source": upstream.get(fixture, "CEN-derived XRechnung mutation"),
                "sha256": hashlib.sha256(fixture.read_bytes()).hexdigest()}
        try:
            valid, expected, stages, report = reference_results[item['sha256']]
            if hashlib.sha256(fixture.read_bytes()).hexdigest() != item['sha256']:
                raise ValueError('Fixture changed after reference validation')
            if batch_error:
                raise ValueError('Native batch failed: ' + batch_error)
            result = native_by_path[str(fixture)]
            (out/(fixture.stem+".native.json")).write_text(json.dumps(result,indent=2),encoding='utf-8')
            if result.get('error'):
                raise ValueError('Native batch validation error: '+result['error'])
            native_errors=[i for i in result["issues"] if i["severity"] in ("error", "fatal")]
            infrastructure=[i for i in native_errors if i["stage"] in ("configuration", "validation") or i["stage"] == "schematron" and not i["rule"]]
            if infrastructure:
                raise ValueError("Native execution failure: " + json.dumps(infrastructure, sort_keys=True))
            native_xml=not any(i["stage"] in ("xml", "profile") for i in native_errors)
            native_schema=native_xml and not any(i["stage"] == "xsd" for i in native_errors)
            if stages.get("val-xml", True) and stages.get("val-xsd", True) and not result["complete"]:
                raise ValueError("Native validation incomplete: " + json.dumps(result["issues"], sort_keys=True))
            actual = collections.Counter((i["rule"] or "UNSPECIFIC", severity(i["severity"]))
                                         for i in result["issues"] if i["stage"] == "schematron")
            reference_xml=stages.get("val-xml", True)
            reference_schema=stages.get("val-xsd", reference_xml)
            details = compare_details(fixture, report, result, severity)
            item.update(details=details, referenceValid=valid, nativeValid=result["valid"],
                referenceXmlValid=reference_xml, nativeXmlValid=native_xml,
                referenceSchemaValid=reference_schema, nativeSchemaValid=native_schema,
                reference=rows(expected), native=rows(actual),
                missing=rows(expected-actual), extra=rows(actual-expected),
                match=valid == result["valid"] and reference_xml == native_xml and reference_schema == native_schema and expected == actual
                    and details["scenarioMatch"] and details["stageMatch"] is not False
                    and not details["locationDifferences"])
        except (ValueError, OSError, KeyError, subprocess.SubprocessError, ET.ParseError) as exc:
            item.update(match=False, error=str(exc))
        item["classification"] = classify(item, "reference")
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
    if not single and any(not row["match"] and "error" not in row for row in summary):
        from replay_disagreement import minimize_first
        try:
            minimize_first(summary, all_fixtures, jar, config, out)
        except (ValueError, OSError, subprocess.SubprocessError) as exc:
            print("No stable reduction:", exc)
    if not summary or not all(item["match"] for item in summary):
        sys.exit(1)

if __name__ == "__main__":
    main()
