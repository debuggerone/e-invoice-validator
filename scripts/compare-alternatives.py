#!/usr/bin/env python3
"""Compare three pinned external engines against the native SDK, retaining raw diagnostics."""
import importlib.util
import collections
import hashlib
from reference_discrepancies import classify
from reference_locations import Locations, location_deltas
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

class UnsupportedReferenceProfile(ValueError):
    pass

def main():
    engine, temp, config = sys.argv[1:]
    temp, config = pathlib.Path(temp), pathlib.Path(config).resolve()
    scenario_inventory=json.loads(pathlib.Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text(encoding='utf-8'))
    scenario_bytes=(config/'scenarios.xml').read_bytes()
    if hashlib.sha256(scenario_bytes).hexdigest()!=scenario_inventory['scenario_asset_sha256']:
        raise ValueError('Scenario override source does not match the pinned KoSIT configuration')
    scenario_overrides={}
    for scenario in scenario_inventory['scenarios']:
        for identity in scenario['document_identifiers']:
            key=(scenario['syntax'],identity)
            if key in scenario_overrides: raise ValueError('Ambiguous pinned XRechnung scenario')
            scenario_overrides[key]={entry['rule_id']:kosit.severity(entry['level']) for entry in scenario['severity_overrides']}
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
    limitations=json.loads(pathlib.Path('docs/validation/alternative-reference-known-differences.json').read_text(encoding='utf-8'))
    known={(entry['engine'],entry['fixtureSha256']):entry for entry in limitations['entries']}
    if len(known)!=len(limitations['entries']):
        raise ValueError('Duplicate known alternative reference difference')
    reference_dir=out/'kosit'
    reference_dir.mkdir(exist_ok=True)
    jar=temp/'validator-1.6.3-standalone.jar'
    reference_results=kosit.reference_batch(jar,config,reference_dir,cases)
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
            ref_valid,ref_diagnostics,stages,reference_file=reference_results[row['sha256']]
            if hashlib.sha256(path.read_bytes()).hexdigest()!=row['sha256']:
                raise ValueError('Fixture identity changed after KoSIT validation')
            native_errors=[i for i in report['issues'] if i['severity'] in ('error','fatal')]
            if any(i['stage'] in ('configuration','validation') or i['stage']=='schematron' and not i.get('rule') for i in native_errors):
                raise ValueError('Native execution failure')
            native_xml=not any(i['stage'] in ('xml','profile') for i in native_errors)
            native_xsd=native_xml and not any(i['stage']=='xsd' for i in native_errors)
            ref_xml=stages.get('val-xml',True)
            ref_xsd=stages.get('val-xsd',ref_xml)
            if ref_xml and ref_xsd and not report['complete']:
                raise ValueError('Native validation incomplete')
            native_ref=collections.Counter((i['rule'] or 'UNSPECIFIC',kosit.severity(i['severity'])) for i in report['issues'] if i['stage']=='schematron')
            ref_match=ref_valid==report['valid'] and ref_xml==native_xml and ref_xsd==native_xsd and ref_diagnostics==native_ref
            details = kosit.compare_details(path, reference_file, report, kosit.severity)
            ref_match = ref_match and details['scenarioMatch'] and details['stageMatch'] is not False and not details['locationDifferences']
            row['kositDetails'] = details
            row['kositReference']={'fixtureSha256':row['sha256'],'validatorVersion':'1.6.3',
                'validatorSha256':hashlib.sha256(jar.read_bytes()).hexdigest(),
                'scenarioSha256':hashlib.sha256(scenario_bytes).hexdigest(),
                'reportSha256':hashlib.sha256(reference_file.read_bytes()).hexdigest(),
                'valid':ref_valid,'xmlValid':ref_xml,'schemaValid':ref_xsd,
                'diagnostics':kosit.rows(ref_diagnostics),'nativeMatch':ref_match}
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
            occurrences = []
            external_scenario = None
            if engine == "mustang":
                root = ET.fromstring(result.stdout)
                summary = root.find("summary")
                if summary is None or summary.get("status") not in ("valid", "invalid"):
                    raise ValueError("Missing Mustang verdict")
                valid = summary.get("status") == "valid"
                external_scenario = summary.get("profile")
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
                        level = {"error":"error", "warning":"warning", "notice":"information", "exception":"error"}[tag]
                        diagnostics[match.group(1), level] += 1
                        occurrences.append(dict(rule=match.group(1), raw=tag, level=level,
                            stage=finding.get("stage"), path=finding.get("location") or finding.get("xpath")))
                    elif tag in ("error", "exception"):
                        if "schema validation fails:" in message.lower():
                            schema_error = True
                        else:
                            other_errors.append(message)
                if other_errors:
                    if all(message.startswith('Unsupported XR version') for message in other_errors):
                        raise UnsupportedReferenceProfile('Unmapped Mustang execution or validation errors: ' + '; '.join(other_errors))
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
                external_scenario = document.get("profile") or document.get("scenario")
                for finding in document["findings"]:
                    if engine == "go" and (finding.get("source") != "schematron" or not finding.get("rule")):
                        continue
                    level = finding.get("severity", "").lower()
                    if level == "other":
                        level = (finding.get("flag") or finding.get("role") or "").lower()
                    occurrences.append(dict(rule=finding["rule" if engine == "go" else "id"],
                        raw=finding.get("flag") or finding.get("role") or finding.get("severity"),
                        level=kosit.severity(level), stage=finding.get("source") or finding.get("stage"),
                        path=finding.get("location") or finding.get("xpath")))
                if valid != (result.returncode == 0):
                    raise ValueError("External exit code disagrees with report")
            raw_diagnostics=diagnostics.copy()
            invoice=ET.fromstring(path.read_bytes());root_name=invoice.tag
            if root_name=='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}CrossIndustryInvoice':
                document_syntax='cii';identifier=invoice.findtext('{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}ExchangedDocumentContext/{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}GuidelineSpecifiedDocumentContextParameter/{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}ID')
            else:
                document_syntax='ubl-creditnote' if root_name=='{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote' else 'ubl-invoice';identifier=invoice.findtext(kosit.CBC+'CustomizationID')
            overrides=scenario_overrides.get((document_syntax,identifier))
            if overrides is not None:
                diagnostics=collections.Counter()
                for (rule,level),count in raw_diagnostics.items(): diagnostics[rule,overrides.get(rule,level)]+=count
            resolver = Locations(path)
            for occurrence in occurrences:
                occurrence["level"] = (overrides or {}).get(occurrence["rule"], occurrence["level"])
                expr = occurrence["path"]
                occurrence["node"] = resolver.resolve(expr) if isinstance(expr, str) else None
            delta, unknown = location_deltas(details["nativeOccurrences"], occurrences)
            row.update(externalScenario=external_scenario, externalOccurrences=occurrences,
                       externalLocationDifferences=delta, externalUnresolvedLocations=unknown)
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
                           externalRawDiagnostics=kosit.rows(raw_diagnostics),
                           rawDiagnosticMatch=native_diagnostics==raw_diagnostics,
                           rawMissing=kosit.rows(raw_diagnostics-native_diagnostics),
                           rawExtra=kosit.rows(native_diagnostics-raw_diagnostics),
                           appliedScenarioOverrides=overrides,
                           diagnosticComparisonPolicy='Raw external findings are retained; comparison applies only the exact pinned KoSIT scenario severity overrides.',
                           missing=kosit.rows(diagnostics-native_diagnostics), extra=kosit.rows(native_diagnostics-diagnostics))
        except UnsupportedReferenceProfile as exc:
            row['error']=str(exc)
            row['externalCapability']='unsupported-profile'
        except (ValueError, OSError, KeyError, subprocess.SubprocessError, ET.ParseError) as exc:
            row["error"] = str(exc)
        # Match the entire original observation, scoped to this engine and exact
        # fixture, and require a fresh official result equal to the recorded one.
        entry=known.get((engine,row['sha256']))
        reference=row.get('kositReference',{})
        reference_original=entry['kositOriginal'] if entry else {}
        reference_same=(reference.get('valid')==reference_original.get('referenceValid') and
            reference.get('xmlValid')==reference_original.get('referenceXmlValid') and
            reference.get('schemaValid')==reference_original.get('referenceSchemaValid') and
            reference.get('diagnostics')==reference_original.get('reference'))
        original=entry['originalResult'] if entry else {}
        if 'error' in original:
            observation_same=(row.get('externalCapability')=='unsupported-profile' and
                row.get('error')==original['error'])
        else:
            observation_same=all(row.get(key)==original.get(key) for key in
                ('nativeValid','externalValid','nativeSchemaValid','externalSchemaValid','nativeDiagnostics')) and \
                row.get('externalRawDiagnostics')==original.get('externalDiagnostics') and \
                row.get('rawMissing')==original.get('missing') and row.get('rawExtra')==original.get('extra')
        raw_difference=row.get('rawDiagnosticMatch') is False or not row['match']
        known_difference=bool(entry and raw_difference and observation_same and reference_same and reference.get('nativeMatch'))
        row['knownReferenceLimitation']=entry['reason'] if known_difference else None
        row['accepted']=bool(reference.get('nativeMatch') and (known_difference or row['match'] and not raw_difference))
        row["classification"] = ['unsupported-reference-profile'] if row.get('externalCapability')=='unsupported-profile' else classify(row, "external")
        rows.append(row)
        print(json.dumps(row), flush=True)
    (out / "summary.json").write_text(json.dumps(rows, indent=2) + "\n")
    if not rows or not all(row["accepted"] for row in rows):
        sys.exit(1)

if __name__ == "__main__":
    main()
