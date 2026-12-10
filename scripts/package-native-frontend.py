#!/usr/bin/env python3
"""Package the CI-validated NativeAOT frontend and its managed worker."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import zipfile

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('input', type=Path)
parser.add_argument('output', type=Path)
args = parser.parse_args()
var = (ROOT / 'var').resolve()
source, output = args.input.resolve(), args.output.resolve()
if not source.is_relative_to(var) or not output.is_relative_to(var) or output.exists():
    raise ValueError('Input and new output must be below project-local var/')
variants = [suffix for suffix in ('', '.exe')
            if (source / 'frontend' / ('einvoice-native' + suffix)).is_file()
            and (source / 'worker' / ('EInvoice.Validation.Worker' + suffix)).is_file()]
if len(variants) != 1:
    raise ValueError('The matching native frontend and worker executables are required')
report_path = source / 'report.json'
inventory_path = source / 'worker/licenses/dependency-license-inventory.json'
if report_path.is_symlink() or not report_path.is_file() or report_path.stat().st_size > 1_000_000 or not inventory_path.is_file():
    raise ValueError('The CI report and reviewed dependency-license inventory are required')
report = json.loads(report_path.read_text(encoding='utf-8'))
if not isinstance(report, dict) or not isinstance(report.get('fixtures'), list) or {item.get('exit') for item in report['fixtures'] if isinstance(item, dict)} != {0, 2}:
    raise ValueError('The CI report must include valid and rejected fixture outcomes')
files = []
for directory in ('frontend', 'worker'):
    root = source / directory
    if not root.is_dir() or root.is_symlink():
        raise ValueError('Missing publish output')
    for path in sorted(root.rglob('*')):
        if path.is_symlink():
            raise ValueError('Linked publish output is prohibited')
        if path.is_file():
            files.append((path, path.relative_to(source).as_posix()))
if not files or len(files) > 10_000 or sum(p.stat().st_size for p, _ in files) > 1_000_000_000:
    raise ValueError('Unexpected publish output size')
output.parent.mkdir(parents=True, exist_ok=True)
dotnet_value = os.environ.get('DOTNET_ROOT') or shutil.which('dotnet')
if not dotnet_value:
    raise ValueError('The .NET installation is unavailable for runtime notices')
dotnet_root = Path(dotnet_value).resolve()
if dotnet_root.is_file():
    dotnet_root = dotnet_root.parent
runtime_notices = [dotnet_root / 'LICENSE.txt', dotnet_root / 'ThirdPartyNotices.txt']
if any(not path.is_file() for path in runtime_notices):
    raise ValueError('The .NET runtime notices are unavailable')
with zipfile.ZipFile(output, 'x', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
    for path, name in files:
        archive.write(path, name)
    archive.write(ROOT / 'LICENSE', 'LICENSE')
    archive.write(ROOT / 'NOTICE', 'NOTICE')
    archive.write(ROOT / 'COMMERCIAL-LICENSING.md', 'COMMERCIAL-LICENSING.md')
    archive.write(ROOT / 'docs/licensing.md', 'licenses/third-party.md')
    for path in runtime_notices:
        archive.write(path, 'licenses/dotnet/' + path.name)
    archive.write(ROOT / 'docs/native-aot.md', 'README.md')
    archive.write(report_path, 'report.json')
with output.open('rb') as stream:
    digest = hashlib.file_digest(stream, 'sha256').hexdigest()
(output.parent / 'SHA256SUMS').write_bytes((digest + '  ' + output.name + '\n').encode('ascii'))
