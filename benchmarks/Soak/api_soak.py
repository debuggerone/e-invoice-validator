#!/usr/bin/env python3
"""Exercise synthetic API requests, rejection, graceful restart and process resources."""
import concurrent.futures
import json
import os
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

if len(sys.argv) != 8:
    raise SystemExit('Usage: api_soak.py DOTNET API_DLL PACKAGE VERSION FIXTURE SECONDS OUTPUT')
dotnet, api, package, version, fixture, seconds, output = sys.argv[1:]
seconds = int(seconds)
if not 30 <= seconds <= 7200:
    raise SystemExit('Duration must be between 30 and 7200 seconds')
xml = Path(fixture).read_bytes()
output = Path(output)
output.parent.mkdir(parents=True, exist_ok=True)
with socket.socket() as sock:
    sock.bind(('127.0.0.1', 0))
    port = sock.getsockname()[1]
url = f'http://127.0.0.1:{port}'
env = {key: value for key, value in os.environ.items() if not key.startswith('EINVOICE_')}
env.update(ASPNETCORE_URLS=url, EINVOICE_API_KEY='synthetic-soak-key',
           EINVOICE_RULE_PACKAGE_PATH=str(Path(package).resolve()), EINVOICE_RULE_VERSION=version,
           EINVOICE_API_MAX_CONCURRENT_REQUESTS='4', EINVOICE_TRUST_MODE='development')
for key in ('EINVOICE_VALIDATION_WORKER', 'EINVOICE_VALIDATION_BWRAP', 'EINVOICE_VALIDATION_WORKER_ROOT',
            'EINVOICE_RULE_PUBLIC_KEY_PATH', 'EINVOICE_RULE_SIGNATURE_PATH', 'EINVOICE_PREWARM_RULES'):
    env.pop(key, None)
started = time.monotonic()
process = None
log = output.with_suffix('.log').open('w', encoding='utf-8')
samples = []
resources = []
problems = []
restart_count = 0
faults = 0
baseline = None


def start():
    child = subprocess.Popen([dotnet, api], env=env, stdout=log, stderr=subprocess.STDOUT)
    for _ in range(300):
        if child.poll() is not None:
            raise RuntimeError(f'API exited during startup: {child.returncode}')
        try:
            with urllib.request.urlopen(url + '/healthz', timeout=1) as response:
                if response.status == 200:
                    return child
        except (urllib.error.URLError, TimeoutError):
            time.sleep(.1)
    child.kill()
    child.wait()
    raise TimeoutError('API did not start')


def stop(child):
    child.terminate()
    try:
        child.wait(timeout=30)
    except subprocess.TimeoutExpired:
        child.kill()
        child.wait()
        raise TimeoutError('API did not stop gracefully')
    if child.returncode != 0:
        raise RuntimeError(f'API shutdown exited {child.returncode}')


def request():
    before = time.monotonic()
    req = urllib.request.Request(url + '/v1/invoices/validate', data=xml, headers={
        'Authorization': 'Bearer synthetic-soak-key', 'Content-Type': 'application/xml'}, method='POST')
    with urllib.request.urlopen(req, timeout=60) as response:
        value = json.load(response)
    issues = sorted((x.get('stage'), x.get('rule') or '', x.get('severity')) for x in value['issues'])
    return (value['complete'], value['isValid'], issues), (time.monotonic() - before) * 1000


def resource(pid):
    status = Path(f'/proc/{pid}/status').read_text()
    values = dict(line.split(':', 1) for line in status.splitlines() if ':' in line)
    return {'seconds': time.monotonic() - started,
            'rssKiB': int(values['VmRSS'].strip().split()[0]),
            'threads': int(values['Threads'].strip()),
            'fileDescriptors': len(list(Path(f'/proc/{pid}/fd').iterdir()))}

try:
    process = start()
    baseline, _ = request()
    if not baseline[0]:
        raise RuntimeError('Baseline validation incomplete')
    first = resource(process.pid)
    while time.monotonic() - started < seconds:
        with concurrent.futures.ThreadPoolExecutor(max_workers=4) as executor:
            for signature, elapsed in executor.map(lambda _: request(), range(4)):
                if signature != baseline:
                    raise RuntimeError('API validation result changed')
                samples.append(elapsed)
        resources.append(resource(process.pid))
        if faults == 0:
            try:
                urllib.request.urlopen(urllib.request.Request(url + '/v1/invoices/validate', data=xml,
                    headers={'Content-Type': 'application/xml'}, method='POST'), timeout=10)
                raise RuntimeError('Unauthenticated request accepted')
            except urllib.error.HTTPError as error:
                if error.code != 401:
                    raise
                faults += 1
        if restart_count == 0:
            stop(process)
            process = start()
            restart_count += 1
            after_restart, _ = request()
            if after_restart != baseline:
                raise RuntimeError('API result changed after restart')
            first = resource(process.pid)
        time.sleep(.25)
    final = resource(process.pid)
    if final['rssKiB'] - first['rssKiB'] > 524288:
        problems.append('API RSS grew by more than 512 MiB')
    if final['fileDescriptors'] - first['fileDescriptors'] > 128:
        problems.append('API file descriptors grew by more than 128')
    if final['threads'] - first['threads'] > 64:
        problems.append('API threads grew by more than 64')
    if not samples or restart_count != 1 or faults != 1:
        problems.append('API did not complete every required phase')
except Exception as error:
    problems.append(f'{type(error).__name__}: {error}')
finally:
    if process is not None and process.poll() is None:
        try:
            stop(process)
        except Exception as error:
            problems.append(f'{type(error).__name__}: {error}')
    log.close()
    output.write_text(json.dumps({'schemaVersion': 1, 'requestedSeconds': seconds,
        'elapsedSeconds': time.monotonic() - started, 'restartCount': restart_count, 'faults': faults,
        'latencyMs': samples, 'resources': resources, 'problems': problems}, indent=2) + '\n')
if problems:
    raise SystemExit('; '.join(problems))
print(f'API soak completed: {len(samples)} requests, {restart_count} restart')
