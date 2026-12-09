#!/usr/bin/env python3
"""Package precompiled T111/T71 XSLT and verified UBL schemas for local use.

Run only with the pinned compiler and source preparation pipeline. Generated
asset hashes are local build fingerprints, not independent signatures.
"""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
from urllib.request import urlopen

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("ubl_schemas", type=Path)
parser.add_argument("compiled", type=Path)
parser.add_argument("output", type=Path)
args = parser.parse_args()
root = args.output.resolve()
if root.exists():
    raise SystemExit("Output already exists")
schemas = args.ubl_schemas.resolve()
if not (schemas / "maindoc/UBL-ApplicationResponse-2.1.xsd").is_file():
    raise SystemExit("Missing ApplicationResponse XSD")
root.mkdir(parents=True)
assets = []

def copy(source, relative):
    if source.is_symlink() or not source.is_file():
        raise ValueError(f"Invalid source asset: {source}")
    target = root / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
    assets.append({"path": relative.as_posix(), "sha256": hashlib.sha256(target.read_bytes()).hexdigest()})

for path in sorted(schemas.rglob("*")):
    if path.is_file():
        copy(path, Path("syntax/ubl") / path.relative_to(schemas))
for name in ("T111", "T71"):
    copy(args.compiled / (name + ".xslt"), Path("rules") / (name + ".xslt"))
lists = {
    "OPStatusReason.xml": "a567fee725b6eaec5ab99c4962c63e0d17bcf2c8d6ca3ba19e97bc977c92ef9c",
    "OPStatusAction.xml": "26851860b8983839f96b1a113bbca295b67c62d13b51a12f4143bc8c47e68f2c",
    "UNCL4343-T111.xml": "a3062fb8ee9fbc510f5791e9fa7eb77a8703c51fa48ee259683667f97da817e3",
    "ClarificationListID.xml": "b6dddfe07797d664f4a103100cb10b17de81bc7340f1b3dea2c888173c8623e4",
}
for name, digest in lists.items():
    url = f"https://raw.githubusercontent.com/OpenPEPPOL/poacc-upgrade-3/08e0408427c858f7bebc372ea92f34252f799ce9/structure/codelist/{name}"
    with urlopen(url, timeout=30) as response:
        content = response.read(1_000_001)
    if len(content) > 1_000_000 or hashlib.sha256(content).hexdigest() != digest:
        raise ValueError(f"T111 code list hash mismatch: {name}")
    target = root / "codelists" / name
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(content)
    assets.append({"path": target.relative_to(root).as_posix(), "sha256": digest})
preload = "syntax/ubl/common/UBL-xmldsig-core-schema-2.1.xsd"
if not any(x["path"] == preload for x in assets):
    raise ValueError("Missing UBL XML signature preload")
manifest = {
    "version": "poacc-3.1-08e04084",
    "sourceCommit": "08e0408427c858f7bebc372ea92f34252f799ce9",
    "assets": assets,
    "schema": "syntax/ubl/maindoc/UBL-ApplicationResponse-2.1.xsd",
    "schemaPreloads": [preload],
    "internalDtdSchemas": [preload],
    "t111": "rules/T111.xslt",
    "t71": "rules/T71.xslt",
}
(root / "response-rules.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
