#!/usr/bin/env python3
"""Fetch pinned reporting sources and compile with the pinned Schematron compiler."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from urllib.request import urlopen

if len(sys.argv) != 4:
    raise SystemExit("Usage: prepare-peppol-report-package.py <schematron-checkout> <saxon-jar> <output>")
compiler, saxon, root = map(Path, sys.argv[1:])
commit = "5829a42e67f57c7c17de762a14cd202127b4a1d7"
if subprocess.check_output(["git", "-C", str(compiler), "rev-parse", "HEAD"], text=True).strip() != "77dcd36c53d12ed786c144ece3b2af7694abdc56":
    raise ValueError("Unexpected Schematron compiler")
if subprocess.check_output(["git", "-C", str(compiler), "status", "--porcelain", "--untracked-files=all"], text=True).strip():
    raise ValueError("Schematron checkout is not clean")
if hashlib.sha256(saxon.read_bytes()).hexdigest() != "491d8edf4ec811d15c2b2417b007218b9b938f15e4dfbad004025beb4e70e960":
    raise ValueError("Unexpected Saxon compiler")
sources = {
    "tsr.sch": ("src/tsr/trn-transaction_statistics/schematron/peppol-transaction-statistics-reporting-1.0.4.sch", "236a76ad14d76c184d036bb0b440b44a532d283b83782803792f4ef907315171"),
    "tsr.xsd": ("src/tsr/trn-transaction_statistics/resources/xsd/peppol-transaction-statistics-reporting-1.0.xsd", "5fd4422746d644666b68b42b02fc774859ad358f9ddf8a17239784fd71a9c99e"),
    "eusr.sch": ("src/eusr/trn-end_user_statistics/schematron/peppol-end-user-statistics-reporting-1.1.4.sch", "cac14962aceeef164c2be6d537fb21f1b9bc3e4f74aabf5e3fd1254170f72d88"),
    "eusr.xsd": ("src/eusr/trn-end_user_statistics/resources/xsd/peppol-end-user-statistics-reporting-1.1.xsd", "d1b87dbfd1749fae94569d1fa09ddb382a2fd2cd9351a755291878921a963f52"),
}
root.mkdir(parents=True, exist_ok=False)
for name, (path, digest) in sources.items():
    url = f"https://raw.githubusercontent.com/OpenPEPPOL/edec-reporting/{commit}/{path}"
    with urlopen(url, timeout=30) as response:
        data = response.read(10_000_001)
    if len(data) > 10_000_000 or hashlib.sha256(data).hexdigest() != digest:
        raise ValueError(f"Reporting source hash mismatch: {path}")
    (root / name).write_bytes(data)
code = compiler / "trunk/schematron/code"
for name in ("tsr", "eusr"):
    source = root / (name + ".sch")
    for stage, suffix in (("iso_dsdl_include", ".included.xml"), ("iso_abstract_expand", ".expanded.xml"), ("iso_svrl_for_xslt2", ".xslt")):
        output = root / (name + suffix)
        subprocess.run(["java", "-cp", str(saxon), "net.sf.saxon.Transform", f"-s:{source}", f"-xsl:{code / (stage + '.xsl')}", f"-o:{output}"], check=True)
        source = output
assets = []
for name in ("tsr.xsd", "eusr.xsd", "tsr.xslt", "eusr.xslt"):
    assets.append({"path": name, "sha256": hashlib.sha256((root / name).read_bytes()).hexdigest()})
(root / "report-rules.json").write_text(json.dumps({"version": "tsr-1.0.4-eusr-1.1.4", "sourceCommit": commit, "assets": assets}, indent=2) + "\n")
