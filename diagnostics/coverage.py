"""Measure rule-ID mappings independently from validation witness coverage."""
import hashlib
import json
from pathlib import Path
import sys

source = Path(sys.argv[1]).read_bytes()
if hashlib.sha256(source).hexdigest() != 'c389636a9c7664301bbbdf1c8a14c64630619af926b9007362da18a8bebd407d':
    raise ValueError('Expected the published 1.1.0 inventory')
data = json.loads(source)
catalogue = {r["Rule"]: r for r in json.loads(Path(sys.argv[2]).read_text())}
rows = []
for profile in data["profiles"]:
    rules = {r["id"] for r in profile["rules"] if r["status"] not in ("unreachable", "not_applicable")}
    for locale, cause, fix in [("en","English","Fix"), ("de","German","GermanFix")]:
        mapped = sorted(key for key in rules & catalogue.keys() if catalogue[key][cause] and catalogue[key][fix]
                        and catalogue[key]["Source"])
        rows.append(dict(standard=profile["standard"], syntax=profile["syntax"], profile=profile["profile"],
                         language=locale, mapped=mapped, total=len(rules), unmapped=sorted(rules-set(mapped))))
Path(sys.argv[3]).write_text(json.dumps(dict(baseline=data["commit"], profiles=rows), indent=2))
