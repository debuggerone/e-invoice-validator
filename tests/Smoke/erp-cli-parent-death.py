#!/usr/bin/env python3
"""Check that a terminated Linux CLI supervisor does not orphan its validation worker."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time

if len(sys.argv) != 3 or not sys.platform.startswith('linux'):
    raise SystemExit('Usage on Linux: erp-cli-parent-death.py <absolute-cli.dll> <valid-invoice.json>')
root = Path(__file__).resolve().parents[2]
scratch_root = root / 'var/ci/tmp'
scratch_root.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix='erp-parent-death-', dir=scratch_root) as temporary:
    work = Path(temporary)
    marker = work / 'started.json'
    worker = work / 'blocking-worker'
    worker.write_text('''#!/usr/bin/python3
import json, os, time
with open('/proc/self/stat') as stat: start = stat.read().rsplit(')', 1)[1].split()[19]
with open(%r, 'w') as output: json.dump({'pid': os.getpid(), 'start': start}, output)
time.sleep(60)
''' % str(marker), encoding='utf-8')
    worker.chmod(0o700)
    environment = dict(os.environ, EINVOICE_VALIDATION_WORKER=str(worker), EINVOICE_CLI_TIMEOUT_SECONDS='90')
    for key in ('EINVOICE_RULE_PUBLIC_KEY_PATH', 'EINVOICE_RULE_SIGNATURE_PATH', 'EINVOICE_IDEMPOTENCY_KEY'):
        environment.pop(key, None)
    process = subprocess.Popen(['dotnet', sys.argv[1], 'issue-xml', str(work), 'synthetic', sys.argv[2], '-'],
                               stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, env=environment)
    worker_pid = None
    worker_start = None
    try:
        deadline = time.monotonic() + 20
        while not marker.exists() and process.poll() is None and time.monotonic() < deadline:
            time.sleep(.05)
        if not marker.exists(): raise SystemExit('Synthetic worker did not start')
        identity = json.loads(marker.read_text())
        worker_pid, worker_start = identity['pid'], identity['start']
        process.kill()
        process.wait(timeout=5)
        deadline = time.monotonic() + 10
        while time.monotonic() < deadline:
            stat_path = Path('/proc') / str(worker_pid) / 'stat'
            if not stat_path.exists() or stat_path.read_text().rsplit(')', 1)[1].strip().startswith('Z'):
                break
            time.sleep(.05)
        else:
            raise SystemExit('Validation worker survived its CLI supervisor')
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()
        if worker_pid is not None:
            stat_path = Path('/proc') / str(worker_pid) / 'stat'
            try:
                if stat_path.read_text().rsplit(')', 1)[1].split()[19] == worker_start:
                    os.kill(worker_pid, 9)
            except FileNotFoundError: pass
            except ProcessLookupError: pass
print('CLI parent death terminated the synthetic validation worker.')
