#!/usr/bin/env python3
"""Probe inherited Linux resource limits using a synthetic validation worker."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

if len(sys.argv) != 3:
    raise SystemExit('Usage: erp-cli-isolation.py <absolute-cli.dll> <valid-invoice.json>')
if not sys.platform.startswith('linux'):
    raise SystemExit('The inherited rlimit probe requires Linux')
root = Path(__file__).resolve().parents[2]
scratch_root = root / 'var/ci/tmp'
scratch_root.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix='erp-limits-', dir=scratch_root) as temporary:
    work = Path(temporary)
    observed = work / 'limits.json'
    worker = work / 'synthetic-worker'
    worker.write_text('''#!/usr/bin/python3
import json, resource, struct, sys
header = sys.stdin.buffer.read(4)
length = struct.unpack('>I', header)[0]
metadata = json.loads(sys.stdin.buffer.read(length))
remaining = metadata['XmlLength']
while remaining:
    part = sys.stdin.buffer.read(min(remaining, 65536))
    if not part: raise SystemExit(1)
    remaining -= len(part)
with open(%r, 'w') as out:
    json.dump({name: resource.getrlimit(getattr(resource, name)) for name in ('RLIMIT_AS','RLIMIT_DATA','RLIMIT_NPROC','RLIMIT_FSIZE','RLIMIT_NOFILE')}, out)
json.dump({'Result': {'Issues': [], 'Complete': True}, 'Error': None}, sys.stdout)
''' % str(observed), encoding='utf-8')
    worker.chmod(0o700)
    environment = dict(os.environ, EINVOICE_VALIDATION_WORKER=str(worker), EINVOICE_CLI_MEMORY_MIB='4096', EINVOICE_CLI_TIMEOUT_SECONDS='30')
    for key in ('EINVOICE_RULE_PUBLIC_KEY_PATH', 'EINVOICE_RULE_SIGNATURE_PATH'):
        environment.pop(key, None)
    result = subprocess.run(['dotnet', sys.argv[1], 'issue-xml', str(work), 'synthetic', sys.argv[2], '-'],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
    if result.returncode != 0 or not result.stdout.lstrip().startswith(b'<') or b'Invoice' not in result.stdout[:256]:
        raise SystemExit('Synthetic isolated issuance failed: ' + result.stderr.decode('utf-8', 'replace'))
    limits = json.loads(observed.read_text(encoding='utf-8'))
    expected = {'RLIMIT_AS': 16 * 4096 * 1024 * 1024, 'RLIMIT_DATA': 4096 * 1024 * 1024, 'RLIMIT_NPROC': 512, 'RLIMIT_FSIZE': 1073741824, 'RLIMIT_NOFILE': 1024}
    for key, bound in expected.items():
        soft, hard = limits[key]
        if soft < 0 or hard < 0 or soft > bound or hard > bound:
            raise SystemExit(key + ' was not inherited by the worker')
    # The validator protocol is bounded at 8 MB; an intentionally oversized
    # warning makes the CLI's diagnostic exceed the supervisor's 4 MB cap.
    # A valid XML file has already been staged by then and must not be promoted.
    script = worker.read_text(encoding='utf-8')
    old = "json.dump({'Result': {'Issues': [], 'Complete': True}, 'Error': None}, sys.stdout)"
    new = "json.dump({'Result': {'Issues': [{'Stage': 'rules', 'Severity': 'warning', 'Message': chr(1) * 700000}], 'Complete': True}, 'Error': None}, sys.stdout)"
    if old not in script: raise SystemExit('Synthetic worker fixture changed')
    worker.write_text(script.replace(old, new), encoding='utf-8')
    destination = work / 'preserved.xml'
    destination.write_bytes(b'unchanged')
    limited = subprocess.run(['dotnet', sys.argv[1], 'issue-xml', str(work), 'synthetic', sys.argv[2], str(destination)],
                             stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
    if limited.returncode != 3 or limited.stdout or json.loads(limited.stderr).get('error') != 'cli-isolation' or destination.read_bytes() != b'unchanged':
        raise SystemExit('Supervisor published output after its diagnostic limit was exceeded')
    if list(work.glob('.einvoice-supervised-*.tmp')):
        raise SystemExit('Supervisor did not clean the staged artifact')
print('ERP CLI worker inherited the expected hard resource limits.')
