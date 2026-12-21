"""Public CLI protocol. Keep stdout machine-readable and failure paths side-effect free."""
import json
from pathlib import Path
import subprocess
import sys

def invoke(code, *args):
    p = subprocess.run([*sys.argv[1:], *args], text=True, capture_output=True, timeout=45)
    assert p.returncode == code, (args, p.returncode, p.stderr[:300])
    return p

help_text = invoke(0, '--help')
assert not help_text.stderr and 'einvoice countries' in help_text.stdout
invalid = invoke(64, 'unknown-operation')
assert not invalid.stdout and invalid.stderr == help_text.stdout
routes = json.loads(invoke(0, 'countries', '--json').stdout)
assert len(routes) > 150
for code, target in [('FR', 'france-'), ('DE', 'validate '), ('IT', 'italy '), ('PL', 'poland '),
                     ('FI', 'finland '), ('DK', 'oioubl '), ('JP', 'validate ')]:
    rows = json.loads(invoke(0, 'countries', code, '--json').stdout)
    assert all(r["code"] == code for r in rows), rows
    assert any(r['code'] == code and r['command'].startswith(target) for r in rows), rows
assert invoke(64, 'countries', 'unknown-country').stderr
assert not invoke(64, 'offline').stdout
