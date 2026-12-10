#!/usr/bin/env python3
"""Prepare Factur-X 1.10 / ZUGFeRD 2.6 from the locally supplied official archive."""
import argparse
import hashlib
import json
import pathlib
import tempfile
import zipfile
import stat

SHA256 = "9d0ef87845a3cf5b710bfb0cbb10406e7412d417e95c05bad3d15cbaf3b8fd9e"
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
    if args.archive.is_symlink() or not args.archive.is_file() or args.archive.stat().st_size > 200_000_000:
        raise ValueError("Missing, linked or oversized source archive")
    # Verify and consume the same bytes, avoiding a second open of the source.
    from io import BytesIO
    data = args.archive.read_bytes()
    if hashlib.sha256(data).hexdigest() != SHA256:
        raise ValueError("Archive checksum mismatch")
    dest = args.destination.resolve()
    var = (pathlib.Path(__file__).resolve().parents[1] / "var").resolve()
    if not dest.is_relative_to(var) or dest == var or dest.exists():
        raise ValueError("Destination must be a new directory below project-local var/")
    dest.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest.parent) as tmp, zipfile.ZipFile(BytesIO(data)) as archive:
        root = pathlib.Path(tmp) / "bundle"
        root.mkdir()
        entries = archive.infolist()
        if len(entries) > 1000 or sum(e.file_size for e in entries) > 256_000_000 or len({e.filename.casefold() for e in entries}) != len(entries):
            raise ValueError("Unexpected archive inventory")
        profiles = {}
        artifacts = {}
        for i, (name, label, identity) in enumerate(PROFILES):
            prefix = f"Schema/{i}_Factur-X_1.10.0_{name}/"
            stem = f"Factur-X_1.10.0_{name}"
            xsl = f"_XSLT_{label}/FACTUR-X_{label}.xslt"
            code = f"_XSLT_{label}/FACTUR-X_{label}_codedb.xml"
            files = [stem + ".xsd"] + [stem + "_urn_un_unece_uncefact_data_standard_" + t + "_100.xsd" for t in ("QualifiedDataType", "ReusableAggregateBusinessInformationEntity", "UnqualifiedDataType")] + [xsl, code]
            keys = []
            for rel in files:
                info = archive.getinfo(prefix + rel)
                if info.file_size > 32 * 1024 * 1024 or stat.S_IFMT(info.external_attr >> 16) not in (0, stat.S_IFREG):
                    raise ValueError("Invalid asset")
                content = archive.read(info)
                output = root / name / rel
                output.parent.mkdir(parents=True, exist_ok=True)
                output.write_bytes(content)
                key = name + "-" + str(len(keys))
                keys.append(key)
                artifacts[key] = {"path": name + "/" + rel, "sha256": hashlib.sha256(content).hexdigest(), "source": "https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-26-deutsch", "license": "See original package terms; redistribution not verified for every asset", "distribution": "download"}
            profiles[name] = {"syntax": "CrossIndustryInvoice", "documentIdentifiers": [identity], "steps": [{"id": "schema", "type": "xsd", "artifact": keys[0], "dependencies": keys[1:4], "resultFormat": "schema-diagnostics", "onFailure": "stop"}, {"id": "business-rules", "type": "xslt", "artifact": keys[4], "dependencies": keys[5:], "resultFormat": "svrl", "onFailure": "continue"}]}
        (root / "manifest.json").write_text(json.dumps({"schemaVersion": 1, "standard": "zugferd", "version": "2.6.0", "artifacts": artifacts, "profiles": profiles}, indent=2) + "\n", encoding="utf-8")
        root.rename(dest)
    print("Imported five verified Factur-X 1.10.0 / ZUGFeRD 2.6.0 XML profiles")

if __name__ == "__main__":
    main()
