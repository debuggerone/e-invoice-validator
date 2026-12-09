#!/usr/bin/env python3
"""Compare three pinned external engines against the native SDK, retaining raw diagnostics."""
import importlib.util
import collections
import hashlib
from reference_discrepancies import classify
import json
import pathlib
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

spec = importlib.util.spec_from_file_location("kosit", pathlib.Path(__file__).with_name("compare-kosit.py"))
kosit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(kosit)

def main():
    engine, temp, config = sys.argv[1:]
    temp, config = pathlib.Path(temp), pathlib.Path(config).resolve()
    out = temp / "alternative-comparison"
    out.mkdir(parents=True, exist_ok=True)
    cases = list(kosit.fixtures(out))
    upstream = {}
    with zipfile.ZipFile(temp / "suite.zip") as archive:
        for entry in archive.infolist():
            if not entry.filename.startswith("instances/") or not entry.filename.lower().endswith(".xml"):
                continue
            if entry.file_size > 40_000_000:
                raise ValueError("Oversized fixture")
            data = archive.read(entry)
            try:
                root = ET.fromstring(data)
            except ET.ParseError:
                continue
            if root.tag not in ("{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice",
                                "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote",
                                "{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}CrossIndustryInvoice"):
                continue
            path = out / ("official-%04d.xml" % len(cases))
            path.write_bytes(data)
            cases.append(path)
            upstream[path] = entry.filename
    if len(cases) <= 8:
        raise ValueError("Missing official corpus")
    inputs=out/"native-batch-input.json"
    outputs=out/"native-batch-output.json"
    inputs.write_text(json.dumps([str(path) for path in cases]),encoding="utf-8")
    native_by_path={}
    batch_error=None
    try:
        native=subprocess.run(["dotnet","run","--no-build","--project","tests/Smoke","--",
            "--compare-xrechnung-batch",str(config),str(inputs),str(outputs)],capture_output=True,text=True,timeout=1800)
        (out/"native-batch.log").write_text(native.stdout+native.stderr,encoding="utf-8")
        native.check_returncode()
        values=json.loads(outputs.read_text(encoding="utf-8"))
        native_by_path={value["path"]:value for value in values}
        if len(native_by_path)!=len(cases) or set(native_by_path)!={str(path) for path in cases}:
            raise ValueError("Native batch omitted or duplicated fixtures")
    except (ValueError,OSError,KeyError,subprocess.SubprocessError) as exc:
        batch_error=str(exc)
    rows = []
    for path in cases:
        row = {"fixture": path.name, "engine": engine, "match": False,
               "source": upstream.get(path, "CEN-derived XRechnung mutation"),
               "sha256": hashlib.sha256(path.read_bytes()).hexdigest()}
        try:
            if batch_error:
                raise ValueError("Native batch failed: " + batch_error)
            report=native_by_path[str(path)]
            (out / (path.stem + ".native.json")).write_text(json.dumps(report,indent=2),encoding="utf-8")
            if report.get("error"):
                raise ValueError("Native batch validation error: " + report["error"])
            if engine == "mustang":
                cmd = ["java", "-jar", str(temp / "Mustang-CLI-2.26.0.jar"), "--action", "validate", "--source", str(path)]
            elif engine == "rust":
                cmd = [str(temp / "rust-validator/bin/einvoice-validate"), "--rules", "xrechnung", "--format", "json", str(path)]
            elif engine == "go":
                cmd = [str(temp / "go-validator/einvoice-validate"), "-format", "json", "-skip-calculation", str(path)]
            else:
                raise ValueError("Unknown validator")
            result = subprocess.run(cmd, capture_output=True, text=True, timeout=120)
            (out / (path.stem + ".external.txt")).write_text(result.stdout)
            (out / (path.stem + ".external.log")).write_text(result.stderr)
            if engine == "mustang":
                root = ET.fromstring(result.stdout)
                summary = root.find("summary")
                if summary is None or summary.get("status") not in ("valid", "invalid"):
                    raise ValueError("Missing Mustang verdict")
                valid = summary.get("status") == "valid"
                # Mustang 2.26.0 emits rule IDs in the message suffix, not an
                # XML attribute. Limit parsing to that version's explicit form.
                diagnostics = collections.Counter()
                other_errors = []
                schema_error = False
                for finding in root.iter():
                    tag = finding.tag.rsplit("}", 1)[-1]
                    if tag not in ("error", "warning", "notice", "exception"):
                        continue
                    message = "".join(finding.itertext())
                    match = re.search(r"\[ID ([A-Za-z0-9_.-]+)\] from [^\r\n]*\)$", message)
                    if match:
                        diagnostics[match.group(1), {"error":"error", "warning":"warning", "notice":"information", "exception":"error"}[tag]] += 1
                    elif tag in ("error", "exception"):
                        if "schema validation fails:" in message.lower():
                            schema_error = True
                        else:
                            other_errors.append(message)
                if other_errors:
                    raise ValueError("Unmapped Mustang execution or validation errors: " + "; ".join(other_errors))
                row["externalSchemaValid"] = not schema_error
            else:
                if result.returncode not in (0, 1):
                    raise ValueError("External execution error: " + str(result.returncode))
                external = json.loads(result.stdout)
                if engine == "go":
                    if not isinstance(external, list) or len(external) != 1:
                        raise ValueError("Unexpected Go report count")
                    document = external[0]
                    if document.get("error"):
                        raise ValueError("Go validator execution failure: " + document["error"])
                    valid = document["valid"]
                    diagnostics = collections.Counter((finding["rule"], kosit.severity(finding["severity"].lower()))
                        for finding in document["findings"] if finding.get("source") == "schematron" and finding.get("rule"))
                    row["externalSchemaValid"] = not any(f.get("source") in ("schema", "xml") and f.get("severity", "").lower() in ("error", "fatal") for f in document["findings"])
                else:
                    documents = external.get("documents", [])
                    if len(documents) != 1 or documents[0].get("error") or documents[0].get("stylesheet_errors"):
                        raise ValueError("Unexpected Rust report or rule execution failure")
                    document = documents[0]
                    if document.get("status") not in ("valid", "invalid"):
                        raise ValueError("Unknown Rust verdict")
                    valid = document["status"] == "valid"
                    diagnostics = collections.Counter()
                    for finding in document["findings"]:
                        if not finding.get("id"):
                            raise ValueError("Rust finding without rule ID")
                        level = finding.get("severity", "").lower()
                        if level == "other":
                            level = (finding.get("flag") or finding.get("role") or "").lower()
                        diagnostics[finding["id"], kosit.severity(level)] += 1
                    row["externalSchemaValid"] = not document.get("schema_errors")
                if valid != (result.returncode == 0):
                    raise ValueError("External exit code disagrees with report")
            native_diagnostics = collections.Counter((issue["rule"], kosit.severity(issue["severity"]))
                for issue in report["issues"] if issue["stage"] == "schematron" and issue.get("rule"))
            native_errors = [issue for issue in report["issues"] if issue["severity"] in ("error", "fatal")]
            native_schema = not any(issue["stage"] in ("xml", "xsd", "profile") for issue in native_errors)
            infrastructure = any(issue["stage"] in ("configuration", "validation") or issue["stage"] == "schematron" and not issue.get("rule") for issue in native_errors)
            external_schema = row.get("externalSchemaValid")
            comparable = diagnostics is not None and report["complete"] and external_schema is True
            schema_rejected = diagnostics is not None and not infrastructure and not native_schema and external_schema is False
            row.update(nativeValid=report["valid"], nativeComplete=report["complete"], externalValid=valid,
                       nativeSchemaValid=native_schema,
                       verdictMatch=report["valid"] == valid, diagnosticsComparable=comparable,
                       match=report["valid"] == valid and (schema_rejected or comparable and native_diagnostics == diagnostics))
            if comparable:
                row.update(nativeDiagnostics=kosit.rows(native_diagnostics), externalDiagnostics=kosit.rows(diagnostics),
                           missing=kosit.rows(diagnostics-native_diagnostics), extra=kosit.rows(native_diagnostics-diagnostics))
        except (ValueError, OSError, KeyError, subprocess.SubprocessError, ET.ParseError) as exc:
            row["error"] = str(exc)
        row["classification"] = classify(row, "external")
        rows.append(row)
        print(json.dumps(row), flush=True)
    (out / "summary.json").write_text(json.dumps(rows, indent=2) + "\n")
    if not rows or not all(row["match"] for row in rows):
        sys.exit(1)

if __name__ == "__main__":
    main()
