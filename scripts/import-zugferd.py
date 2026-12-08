#!/usr/bin/env python3
"""Import the user-supplied official archive without redistributing the original package."""
import argparse
import hashlib
import json
import pathlib
import tempfile
import zipfile
import stat

SHA256 = "4d35c28b486de495b9db58581b1e5b5e38eeaf83b409e813bd8fe1ace7f7d72e"
SIZE = 29295424
PROFILES = [
    ("MINIMUM", "MINIMUM", "urn:factur-x.eu:1p0:minimum"),
    ("BASICWL", "BASIC-WL", "urn:factur-x.eu:1p0:basicwl"),
    ("BASIC", "BASIC", "urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic"),
    ("EN16931", "EN16931", "urn:cen.eu:en16931:2017"),
    ("EXTENDED", "EXTENDED", "urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended"),
]

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("archive", type=pathlib.Path)
    parser.add_argument("destination", type=pathlib.Path)
    args = parser.parse_args()
    if args.archive.stat().st_size != SIZE:
        raise ValueError("Unexpected archive size")
    # Verify and consume the same bytes, avoiding a second open of the source.
    from io import BytesIO
    data = args.archive.read_bytes()
    if len(data) != SIZE or hashlib.sha256(data).hexdigest() != SHA256:
        raise ValueError("Archive checksum mismatch")
    dest = args.destination.resolve()
    if dest.exists():
        raise FileExistsError(dest)
    dest.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent) as tmp, zipfile.ZipFile(BytesIO(data)) as archive:
        root = pathlib.Path(tmp) / "bundle"
        root.mkdir()
        entries = archive.infolist()
        if len(entries) > 1000 or len({e.filename.casefold() for e in entries}) != len(entries):
            raise ValueError("Unexpected archive inventory")
        profiles = []
        for i, (name, label, identity) in enumerate(PROFILES):
            prefix = f"Schema/{i}_Factur-X_1.09.2_{name}/"
            stem = f"Factur-X_1.09.2_{name}"
            xsl = f"_XSLT_{label}/FACTUR-X_{label}.xslt"
            code = f"_XSLT_{label}/FACTUR-X_{label}_codedb.xml"
            files = [stem + ".xsd"] + [stem + "_urn_un_unece_uncefact_data_standard_" + t + "_100.xsd" for t in ("QualifiedDataType", "ReusableAggregateBusinessInformationEntity", "UnqualifiedDataType")] + [xsl, code]
            assets = []
            for rel in files:
                info = archive.getinfo(prefix + rel)
                if info.file_size > 32 * 1024 * 1024 or stat.S_IFMT(info.external_attr >> 16) not in (0, stat.S_IFREG):
                    raise ValueError("Invalid asset")
                content = archive.read(info)
                output = root / name / rel
                output.parent.mkdir(parents=True, exist_ok=True)
                output.write_bytes(content)
                assets.append({"Path": rel, "Sha256": hashlib.sha256(content).hexdigest()})
            profiles.append({"profile": name, "specificationId": identity, "schema": stem + ".xsd", "stylesheet": xsl, "manifest": {"Version": "2.5.2", "Source": "https://www.ferd-net.de/", "License": "See original package terms; redistribution not authorized by this importer", "Assets": assets}})
        (root / "profiles.json").write_text(json.dumps(profiles, indent=2) + "\n", encoding="utf-8")
        root.rename(dest)
    print("Imported five verified Factur-X 1.09.2 XML profiles")

if __name__ == "__main__":
    main()
