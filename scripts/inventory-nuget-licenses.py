#!/usr/bin/env python3
"""Inventory licenses of all restored NuGet dependencies; missing declarations fail closed."""
import json
import os
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
package_root = Path(os.environ.get("NUGET_PACKAGES", root / "var" / "nuget")).resolve()
assets = list(root.glob("src/*/obj/project.assets.json")) + list(root.glob("tests/*/obj/project.assets.json"))
if not assets:
    raise SystemExit("No restored project.assets.json files found")
packages = {}
for asset in assets:
    data = json.loads(asset.read_text(encoding="utf-8"))
    for key, value in data.get("libraries", {}).items():
        if value.get("type") != "package":
            continue
        package_path = value.get("path")
        if not package_path or Path(package_path).is_absolute() or ".." in Path(package_path).parts:
            raise SystemExit(f"Invalid package path for {key}")
        path = (package_root / package_path).resolve()
        if not path.is_relative_to(package_root):
            raise SystemExit(f"Package path escapes cache: {key}")
        nuspecs = list(path.glob("*.nuspec"))
        if len(nuspecs) != 1:
            raise SystemExit(f"Missing or ambiguous nuspec for {key}")
        tree = ET.parse(nuspecs[0])
        licenses = [e for e in tree.iter() if e.tag.rsplit("}", 1)[-1] == "license"]
        if len(licenses) != 1 or licenses[0].get("type") not in ("expression", "file") or not (licenses[0].text or "").strip():
            raise SystemExit(f"Missing license declaration for {key}")
        license_type = licenses[0].get("type")
        license_value = licenses[0].text.strip()
        if license_type == "file":
            license_path = (path / license_value.replace("\\", "/")).resolve()
            if not license_path.is_relative_to(path) or not license_path.is_file():
                raise SystemExit(f"Missing or unsafe license file for {key}")
        packages[key] = {"type": license_type, "value": license_value}
print(json.dumps({"packages": dict(sorted(packages.items()))}, indent=2))
