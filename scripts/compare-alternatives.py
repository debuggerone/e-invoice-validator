#!/usr/bin/env python3
"""Compare three pinned external engines against the native SDK, retaining raw diagnostics."""
import importlib.util
import json
import pathlib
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
    if len(cases) <= 8:
        raise ValueError("Missing official corpus")
    rows = []
    for path in cases:
        row = {"fixture": path.name, "engine": engine, "match": False}
        try:
            native = subprocess.run(["dotnet", "run", "--no-build", "--project", "tests/Smoke", "--",
                                     "--compare-xrechnung", str(config), str(path)], capture_output=True, text=True, timeout=120)
            (out / (path.stem + ".native.json")).write_text(native.stdout)
            (out / (path.stem + ".native.log")).write_text(native.stderr)
            native.check_returncode()
            report = json.loads(native.stdout)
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
            else:
                if result.returncode not in (0, 1):
                    raise ValueError("External execution error: " + str(result.returncode))
                json.loads(result.stdout)
                valid = result.returncode == 0
            row.update(nativeValid=report["valid"], nativeComplete=report["complete"], externalValid=valid,
                       match=report["complete"] and report["valid"] == valid)
        except (ValueError, OSError, KeyError, subprocess.SubprocessError, ET.ParseError) as exc:
            row["error"] = str(exc)
        rows.append(row)
        print(json.dumps(row), flush=True)
    (out / "summary.json").write_text(json.dumps(rows, indent=2) + "\n")
    if not rows or not all(row["match"] for row in rows):
        sys.exit(1)

if __name__ == "__main__":
    main()
