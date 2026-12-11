#!/usr/bin/env python3
"""Prevent accidental redistribution of rule bundles in SDK packages."""
from pathlib import Path
import sys
import zipfile
import xml.etree.ElementTree as ET

if len(sys.argv) != 2:
    raise SystemExit("Usage: check-package-contents.py PACKAGE_DIRECTORY")
packages = list(Path(sys.argv[1]).glob("*.nupkg"))
if not packages:
    raise SystemExit("No NuGet packages found")
for package in packages:
    with zipfile.ZipFile(package) as archive:
        names = archive.namelist()
        if not any(name.lower() == "commercial-licensing.md" for name in names):
            raise SystemExit(f"Commercial licensing contact missing from {package.name}")
        if not any(name.lower() == "notice" for name in names):
            raise SystemExit(f"NOTICE missing from {package.name}")
        if not any(name.lower() == "license" for name in names) or not any(name.lower() == "licenses/third-party.md" for name in names):
            raise SystemExit(f"Project license or third-party inventory missing from {package.name}")
        if not any(name.lower() == "licenses/zugferd-2.5.2.md" for name in names):
            raise SystemExit(f"FeRD notice missing from {package.name}")
        if package.name.lower().startswith("einvoice.edifact.") and "licenses/indice-edi-MIT.txt" not in names:
            raise SystemExit(f"EDI.Net notice missing from {package.name}")
        nuspecs = [name for name in names if name.lower().endswith(".nuspec")]
        if len(nuspecs) != 1:
            raise SystemExit(f"Missing or ambiguous nuspec in {package.name}")
        root = ET.fromstring(archive.read(nuspecs[0]))
        readme = root.findtext("{*}metadata/{*}readme")
        if readme != "README.md" or names.count(readme) != 1:
            raise SystemExit(f"NuGet readme missing or incorrectly declared in {package.name}")
        if archive.read(readme) != (Path(__file__).resolve().parents[1] / "docs" / "nuget-readme.md").read_bytes():
            raise SystemExit(f"Packaged readme differs from the published documentation in {package.name}")
        if root.findtext("{*}metadata/{*}authors") != "jochenschultz":
            raise SystemExit(f"Incorrect NuGet author in {package.name}")
        licenses = [e for e in root.iter() if e.tag.rsplit("}", 1)[-1] == "license"]
        if len(licenses) != 1 or licenses[0].get("type") != "expression" or (licenses[0].text or "").strip() != "AGPL-3.0-only":
            raise SystemExit(f"Incorrect project license metadata in {package.name}")
        for name in names:
            lower = name.lower().replace("\\", "/")
            if lower.endswith((".xsl", ".xslt", ".xsd", ".sch")) or any(part in ("validation-rules", "rule-packages") for part in lower.split("/")):
                raise SystemExit(f"Unreviewed rule asset in {package.name}: {name}")
