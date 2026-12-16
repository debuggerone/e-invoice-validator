"""Diff actual ASP.NET endpoint metadata against the distributable API contract."""
import json
from pathlib import Path
import re
import sys

app = json.loads(Path(sys.argv[1]).read_text())
actual = {x.replace("{id:guid}", "{id}") for x in app["endpoints"]}
spec = Path("docs/openapi-erp-v1.yaml").read_text()
operations = re.findall(r"^  (/[^:\n]+):\n    (get|post):\n(.*?)(?=^  /|^components:)", spec, re.M | re.S)
all_routes = {method.upper() + " " + path for path, method, _ in operations}
required = {method.upper() + " " + path for path, method, body in operations if "x-optional: true" not in body}
regions = {"POST /v1/invoices/" + name + "/{operation}" for name in app["regions"]}
report = dict(observed=sorted(actual), absent=sorted(required - actual),
              undocumented=sorted((actual | regions) - all_routes),
              missingAuth=sorted(path for path, _, body in operations if path.startswith("/v1/") and "bearerAuth" not in body))
print(json.dumps(report, indent=2))
if not required or report["absent"] or report["undocumented"] or report["missingAuth"]:
    raise SystemExit(1)
