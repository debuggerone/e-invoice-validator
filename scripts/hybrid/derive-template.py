#!/usr/bin/env python3
"""Derive a no-attachment test template from an explicitly hash-verified hybrid sample.

This makes no claim that the resulting PDF is PDF/A conformant; the subsequent independent
veraPDF integration run must establish that. Run only on a licensed test fixture.
"""
import json
from pathlib import Path
import resource
import subprocess
import sys
import tempfile

if len(sys.argv) != 4:
    raise SystemExit("usage: derive-template.py QPDF SOURCE OUTPUT")
qpdf, source, output = (Path(arg).resolve() for arg in sys.argv[1:])
var = Path("var").resolve()
if not all(path.is_relative_to(var) for path in (qpdf, source, output)):
    raise SystemExit("qpdf, source and output must be under project var/")
if output.exists():
    raise SystemExit("output already exists")

with tempfile.TemporaryDirectory(prefix="hybrid-template-", dir=var / "runtime" / "hybrid") as temporary:
    work = Path(temporary)
    serial = [0]

    def limit_child():
        resource.setrlimit(resource.RLIMIT_FSIZE, (60_000_000, 60_000_000))
        resource.setrlimit(resource.RLIMIT_CPU, (120, 120))
        resource.setrlimit(resource.RLIMIT_AS, (2_000_000_000, 2_000_000_000))

    def call(args, read_output=False):
        serial[0] += 1
        stdout = work / (str(serial[0]) + ".out")
        stderr = work / (str(serial[0]) + ".err")
        with stdout.open("xb") as out, stderr.open("xb") as err:
            subprocess.run([str(qpdf), *map(str, args)], stdin=subprocess.DEVNULL, stdout=out, stderr=err,
                           check=True, timeout=120, preexec_fn=limit_child)
        if stdout.stat().st_size > 8_000_000 or stderr.stat().st_size > 100_000:
            raise ValueError("qpdf output exceeds configured limits")
        return stdout.read_bytes() if read_output else None

    def index(pdf):
        return json.loads(call(["--json", "--json-key=attachments", "--json-key=encrypt", "--json-key=qpdf", pdf], True))

    def signatures(value):
        if isinstance(value, dict):
            return ("/ByteRange" in value or value.get("/Type") == "/Sig" or value.get("/FT") == "/Sig"
                    or any(signatures(v) for v in value.values()))
        return isinstance(value, list) and any(signatures(v) for v in value)

    original = index(source)
    if original.get("encrypt", {}).get("encrypted") is not False or signatures(original.get("qpdf")):
        raise ValueError("encrypted or signed sample is not accepted")
    attachments = original.get("attachments", {})
    if len(attachments) != 1:
        raise ValueError("sample must contain exactly one attachment")
    key, info = next(iter(attachments.items()))
    if info.get("preferredname", "").lower() not in ("factur-x.xml", "zugferd-invoice.xml", "xrechnung.xml") or len(key) > 1024:
        raise ValueError("sample does not contain a recognized invoice attachment")
    stripped = work / "stripped.pdf"
    call([source, stripped, "--remove-attachment=" + key, "--deterministic-id"])
    stripped_index = index(stripped)
    if stripped_index.get("attachments"):
        raise ValueError("sample attachment removal was incomplete")
    qpdf_info = stripped_index["qpdf"]
    objects = qpdf_info[1]
    catalog_ref = objects["trailer"]["value"]["/Root"]
    catalog_entry = objects["obj:" + catalog_ref]
    catalog = catalog_entry["value"]
    if "/Perms" in catalog or "/Metadata" not in catalog:
        raise ValueError("template is certified or has no XMP")
    catalog.pop("/AF", None)
    patch = work / "patch.json"
    patch.write_text(json.dumps({"qpdf": [qpdf_info[0], {"obj:" + catalog_ref: catalog_entry}]}), encoding="utf-8")
    call([stripped, output, "--update-from-json=" + str(patch), "--deterministic-id"])
    if not output.is_file() or output.stat().st_size > 50_000_000:
        raise ValueError("derived template is missing or too large")
