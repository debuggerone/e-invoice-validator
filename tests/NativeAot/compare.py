#!/usr/bin/env python3
"""Compare a NativeAOT frontend with the managed CLI and report bounded measurements."""
import json
import os
from pathlib import Path
import subprocess
import sys
import time

native, worker, managed_dll, dotnet, rules, root, report, eof_worker = map(Path, sys.argv[1:])
version = '2026-08-31'
inputs = [root / 'tests/Conformance/generated/xrechnung-cii/positive-complete.xml',
          root / 'tests/Conformance/generated/xrechnung-cii/missing-invoice-id.xml']


def run(command):
    start = time.perf_counter()
    result = subprocess.run([str(x) for x in command], capture_output=True, timeout=90)
    return result, round((time.perf_counter() - start) * 1000, 3)


results = []
for invoice in inputs:
    native_result, native_ms = run([native, 'validate', worker, rules, version, invoice])
    managed_result, managed_ms = run([dotnet, managed_dll, 'validate', rules, version, invoice])
    if native_result.returncode != managed_result.returncode or native_result.returncode not in (0, 2):
        raise RuntimeError(f'Native and managed outcomes differ for {invoice.name}: '
                           f'native={native_result.returncode}, managed={managed_result.returncode}; '
                           f'native stderr={native_result.stderr.decode(errors="replace")[:2000]!r}; '
                           f'managed stderr={managed_result.stderr.decode(errors="replace")[:2000]!r}')
    a, b = json.loads(native_result.stdout), json.loads(managed_result.stdout)
    for key in ('Complete', 'IsValid', 'Issues'):
        if a[key] != b[key]:
            raise RuntimeError('Native and managed validation results differ: ' + key)
    results.append({'fixture': invoice.name, 'exit': native_result.returncode,
                    'nativeWorkerMs': native_ms, 'managedMs': managed_ms})
if [item['exit'] for item in results] != [0, 2]:
    raise RuntimeError('Expected one valid and one rejected XRechnung fixture')
missing, _ = run([native, 'validate', worker, rules / 'missing', version, inputs[0]])
if missing.returncode != 3:
    raise RuntimeError('Missing package did not fail as incomplete')
eof_result = subprocess.run([str(native), 'validate', str(eof_worker), str(rules), version, str(inputs[0])],
                            capture_output=True, timeout=15)
if eof_result.returncode != 0 or not json.loads(eof_result.stdout).get('Complete'):
    raise RuntimeError('Worker waiting for input EOF did not complete successfully')
_, native_start = run([native, '--help'])
_, managed_start = run([dotnet, managed_dll, '--help'])
try:
    import resource
    max_rss_kib = resource.getrusage(resource.RUSAGE_CHILDREN).ru_maxrss
except ImportError:
    max_rss_kib = None
report.parent.mkdir(parents=True, exist_ok=True)
report.write_text(json.dumps({'fixtures': results, 'helpStartupNativeMs': native_start,
    'helpStartupManagedMs': managed_start, 'nativeBinaryBytes': native.stat().st_size,
    'managedWorkerDirectoryBytes': sum(p.stat().st_size for p in worker.parent.rglob('*') if p.is_file()),
    'maxChildRssKiBWhenAvailable': max_rss_kib,
    'memoryScope': 'Maximum child RSS across the run; platform-dependent and not a per-request peak.'}, indent=2) + '\n')
