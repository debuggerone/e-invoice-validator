"""Replay full official UBL documents against the LTS binary and direct Saxon-J."""
import hashlib
import io
import json
from pathlib import Path
import subprocess
import traceback
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

CI = Path("var/ci").resolve()
CLI = Path("var/lts/base/src/EInvoice.Cli/bin/Debug/net10.0/EInvoice.Cli.dll").resolve()
PINT = {
    "aunz": ("trn-invoice/example/PINT_AUNZ_invoice.xml", "trn-creditnote/example/AU Credit note.xml"),
    "sg": ("trn-invoice/example/PINT-SG INV example 02 - full valid invoice 1.xml",
           "trn-invoice/example/PINT-SG CN example 01 - Credit Note.xml"),
    "my": ("trn-invoice/example/Invoice-Sample-SA_1.3.2.xml", "trn-invoice/example/CreditNote-Sample-SA_1.3.2.xml"),
}
CBC = "{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}"
CAC = "{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}"
ET.register_namespace("cbc", CBC[1:-1])
ET.register_namespace("cac", CAC[1:-1])


def examples(name, version):
    if name in PINT:
        with zipfile.ZipFile(f"var/upstream/pint/{name}-{version}.zip") as archive:
            return [archive.read(member) for member in PINT[name]]
    lock = json.loads(Path(__file__).with_name("examples.json").read_text())[name]
    with urllib.request.urlopen(lock["url"], timeout=60) as response:
        data = response.read(32_000_001)
    if hashlib.sha256(data).hexdigest() != lock["sha256"]:
        raise ValueError(f"{name} example archive changed")
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        return [archive.read(member) for member in lock["examples"]]


def transform(path, sheet):
    report = path.with_suffix(".svrl")
    subprocess.run(["java", "-Xmx1g", "-cp", CI / "Saxon-HE-10.9.jar", "net.sf.saxon.Transform",
                    f"-s:{path}", f"-xsl:{sheet}", f"-o:{report}"], check=True, timeout=90)
    root = ET.parse(report).getroot()
    if not root.tag.endswith("}schematron-output") or root.find(".//{*}fired-rule") is None:
        raise ValueError(f"No rule execution in {sheet}")
    return {n.get("id"): n.get("flag", "fatal").lower() for n in root.findall(".//{*}failed-assert")}


def replay(name, kind, data, manifest):
    package = CI / name
    profile = next(p for p in manifest["profiles"].values() if p["syntax"] == "Ubl" + kind)
    path = CI / f"{name}-{kind}.xml"
    failures = []
    for case, expected in (("original", 0), ("missing-id", 2), ("wrong-process", 3)):
        root = ET.fromstring(data)
        if case == "missing-id":
            root.remove(root.find(CBC + "ID"))
        elif case == "wrong-process":
            root.find(CBC + "ProfileID").text = "urn:example:incorrect"
        path.write_bytes(data if not expected else ET.tostring(root, encoding="utf-8"))
        result = subprocess.run(["dotnet", CLI, "validate", package, manifest["version"], path],
                                capture_output=True, timeout=120)
        print(name, kind, case, result.returncode, flush=True)
        if result.returncode != expected:
            failures.append((case, result.stdout[:1200], result.stderr[:300]))
        if case != "wrong-process":
            findings = {}
            for step in profile["steps"]:
                if step["type"] == "xslt":
                    sheet = package / manifest["artifacts"][step["artifact"]]["path"]
                    findings.update(transform(path, sheet))
            fatal = [k for k, v in findings.items() if v in ("fatal", "error")]
            if bool(fatal) != bool(expected):
                failures.append((case, "Saxon-J", fatal))
    if failures:
        raise ValueError(failures)


if __name__ == "__main__":
    errors = []
    for name in ("billing", "sb", *PINT):
        try:
            manifest = json.loads((CI / name / "manifest.json").read_text())
            docs = examples(name, manifest["version"])
        except Exception:
            traceback.print_exc()
            errors.append(name)
            continue
        for kind, data in zip(("Invoice", "CreditNote"), docs, strict=True):
            try:
                replay(name, kind, data, manifest)
            except Exception:
                traceback.print_exc()
                errors.append((name, kind))
    if errors:
        raise SystemExit(f"Failures: {errors}")
