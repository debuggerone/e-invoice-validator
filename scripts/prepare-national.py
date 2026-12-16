"""Provision hash-pinned national invoice assets from their original publishers."""
import argparse
import hashlib
import json
from pathlib import Path
import time
import urllib.request

parser = argparse.ArgumentParser()
parser.add_argument("directory", type=Path)
parser.add_argument("--country", choices=["hungary", "italy", "spain", "romania", "austria", "both", "all"], default="all")
parser.add_argument("--examples", action="store_true")
args = parser.parse_args()
args.directory.mkdir(parents=True, exist_ok=True)
manifest = Path(__file__).resolve().parents[1] / "resources/national-schemas.json"
for name, asset in json.loads(manifest.read_text()).items():
    country = "hungary" if "nav-gov-hu/" in asset["url"] else "italy"
    if name in ("ebinterface61.xsd", "at-example.xml"):
        country = "austria"
    elif name == "ro-syntax.zip":
        country = "romania"
    elif name == "facturae.xsd":
        country = "spain"
    selected = args.country == "all" or args.country == country or (
        args.country == "both" and country in ("hungary", "italy")
    ) or (args.country == "spain" and name == "dsig.xsd")
    if not selected or (name.endswith(".xml") and not args.examples):
        continue
    path = args.directory / name
    if path.exists() and hashlib.sha256(path.read_bytes()).hexdigest() == asset["sha256"]:
        continue
    print("Fetching", name, flush=True)
    for attempt in range(3):
        try:
            with urllib.request.urlopen(urllib.request.Request(asset["url"], headers={"User-Agent": "EInvoice-Validator/1.1 (+https://github.com/debuggerone/e-invoice-validator)"}), timeout=30) as response:
                data = response.read(2_000_001)
            break
        except OSError:
            if attempt == 2:
                raise
            time.sleep(3)
    if hashlib.sha256(data).hexdigest() != asset["sha256"]:
        raise SystemExit(f"Unexpected digest for {name}")
    path.write_bytes(data)
