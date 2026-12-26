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
        package_id = root.findtext("{*}metadata/{*}id")
        guide_name = "EInvoice.SDK" if package_id == "EInvoice.Validator.SDK" else package_id
        guide = Path(__file__).resolve().parents[1] / "docs" / "nuget" / f"{guide_name}.md"
        if not package_id or not guide.is_file() or archive.read(readme) != guide.read_bytes():
            raise SystemExit(f"Missing or mismatched package-specific guide in {package.name}")
        body = archive.read(readme).decode("utf-8")
        if not body.startswith(f"# {package_id}\n") or any(token not in body for token in (
            f"dotnet add package {package_id}\n", "```csharp", "## About Allinvoice",
            "https://allinvoice.de/en/impressum/", "## Licensing and support",
        )):
            raise SystemExit(f"Incomplete package guide for {package_id}")
        if root.findtext("{*}metadata/{*}authors") != "jochenschultz":
            raise SystemExit(f"Incorrect NuGet author in {package.name}")
        commercial = "https://allinvoice.de/en/e-rechnung/lizenz/"
        if root.findtext("{*}metadata/{*}projectUrl") != commercial or commercial.encode() not in archive.read(readme):
            raise SystemExit(f"Commercial licence link missing from {package.name}")
        if package_id == "EInvoice.Erp":
            for filename in ("invoice-input-v1.schema.json", "existing-pdf-input-v1.schema.json"):
                schema = Path(__file__).resolve().parents[1] / "schemas" / filename
                if not schema.is_file() or schema.is_symlink() or names.count("schemas/" + filename) != 1 or archive.read("schemas/" + filename) != schema.read_bytes():
                    raise SystemExit(f"ERP JSON integration schema missing or changed in {package.name}: {filename}")
        if package_id == "EInvoice.Validator.SDK":
            for filename in ("invoice-input-v1.schema.json", "invoice-batch-v1.schema.json", "existing-pdf-input-v1.schema.json", "offline-assets-v1.schema.json", "offline-runtime-v1.schema.json"):
                schema = Path(__file__).resolve().parents[1] / "schemas" / filename
                if not schema.is_file() or schema.is_symlink():
                    raise SystemExit(f"Missing source JSON integration schema: {filename}")
                name = "schemas/" + schema.name
                if names.count(name) != 1 or archive.read(name) != schema.read_bytes():
                    raise SystemExit(f"JSON integration schema missing or changed in {package.name}: {name}")
            api_spec = Path(__file__).resolve().parents[1] / "docs" / "openapi-erp-v1.yaml"
            if not api_spec.is_file() or api_spec.is_symlink() or names.count("docs/openapi-erp-v1.yaml") != 1 or archive.read("docs/openapi-erp-v1.yaml") != api_spec.read_bytes():
                raise SystemExit(f"OpenAPI specification missing or changed in {package.name}")
            project_url = root.findtext("{*}metadata/{*}projectUrl")
            repository = root.find("{*}metadata/{*}repository")
            if project_url != "https://github.com/debuggerone/e-invoice-validator" or repository is None or repository.get("type") != "git" or repository.get("url") != project_url:
                raise SystemExit(f"Incorrect SDK repository metadata in {package.name}")
        licenses = [e for e in root.iter() if e.tag.rsplit("}", 1)[-1] == "license"]
        if len(licenses) != 1 or licenses[0].get("type") != "expression" or (licenses[0].text or "").strip() != "AGPL-3.0-only":
            raise SystemExit(f"Incorrect project license metadata in {package.name}")
        for name in names:
            lower = name.lower().replace("\\", "/")
            if lower.endswith((".xsl", ".xslt", ".xsd", ".sch")) or any(part in ("validation-rules", "rule-packages") for part in lower.split("/")):
                raise SystemExit(f"Unreviewed rule asset in {package.name}: {name}")
