#!/usr/bin/env python3
"""Exercise the private workbook importer with synthetic, non-AFNOR data."""
import hashlib
import io
import json
from pathlib import Path
import subprocess
import sys
import zipfile

root = Path(__file__).resolve().parents[3]
work = root / 'var/ci/france/code-list-test'
work.mkdir(parents=True, exist_ok=True)
columns = ['B', 'F', 'J', 'N', 'R', 'U', 'AA', 'AF', 'AJ', 'AM', 'AQ', 'AW', 'AZ', 'BI', 'BK', 'BR', 'BV', 'BZ', 'CC', 'CK', 'CO', 'CS', 'CV', 'CZ']
strings = '<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>TEST</t></si><si><t>X</t></si></sst>'
cells = ''.join(f'<c r="{column}6" t="s"><v>0</v></c>' for column in columns)
cells += '<c r="BE6" t="s"><v>0</v></c><c r="BE13" t="s"><v>0</v></c>'
sheet = '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="6">' + cells + '</row></sheetData></worksheet>'
reason_cells = '<c r="A2" t="s"><v>0</v></c>' + ''.join(f'<c r="{column}2" t="s"><v>1</v></c>' for column in 'IJKLMNOPQR')
reason_sheet = '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="2">' + reason_cells + '</row></sheetData></worksheet>'
stream = io.BytesIO()
with zipfile.ZipFile(stream, 'w') as workbook:
    workbook.writestr('xl/sharedStrings.xml', strings)
    workbook.writestr('xl/worksheets/sheet7.xml', sheet)
    workbook.writestr('xl/worksheets/sheet23.xml', reason_sheet)
archive = work / 'synthetic.zip'
with zipfile.ZipFile(archive, 'w') as source:
    source.writestr('XP_Z12-012_Annexe_A_2026_V1.5_VF.xlsx', stream.getvalue())
digest = hashlib.sha256(archive.read_bytes()).hexdigest()
output = work / 'lists.json'
importer = root / 'scripts/prepare-france-afnor15-codelists.py'
subprocess.run([sys.executable, str(importer), str(archive), digest, str(output)], check=True, timeout=30)
descriptor = json.loads(output.read_text(encoding='utf-8'))
expected_statuses = ['200', '206', '207', '208', '210', '213', '221', '501']
if (len(descriptor['lists']) != len(columns) + 2 + 12 or
        descriptor['lists'].get('cdarReasonStatuses') != expected_statuses or
        any(values != ['TEST'] for name, values in descriptor['lists'].items() if name != 'cdarReasonStatuses')):
    raise RuntimeError('Synthetic workbook extraction did not preserve the intended code values')
bad = subprocess.run([sys.executable, str(importer), str(archive), '0' * 64, str(work / 'bad.json')], capture_output=True, timeout=30)
if bad.returncode == 0 or (work / 'bad.json').exists():
    raise RuntimeError('The importer accepted an untrusted source archive')
print('Private code-list importer exercised with synthetic data.')
