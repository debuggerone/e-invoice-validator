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
metadata = '''<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Codelists for XML Fx - 15 11 26" sheetId="7" r:id="rId7"/><sheet name="Tableau des motifs de STATUTS" sheetId="23" r:id="rId23"/></sheets></workbook>'''
relations = '''<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId7" Target="worksheets/sheet7.xml"/><Relationship Id="rId23" Target="worksheets/sheet23.xml"/></Relationships>'''
stream = io.BytesIO()
with zipfile.ZipFile(stream, 'w') as workbook:
    workbook.writestr('xl/workbook.xml', metadata)
    workbook.writestr('xl/_rels/workbook.xml.rels', relations)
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

# The optional precision descriptor is kept separate so existing list hashes stay stable.
precision_strings = strings.replace('</sst>', '<si><t>JPY</t></si><si><t>USD</t></si><si><t>XXX</t></si><si><t>N.A.</t></si></sst>')
precision_sheet = sheet.replace('<c r="AF6" t="s"><v>0</v></c>', '<c r="AF6" t="s"><v>2</v></c><c r="AH6"><v>0</v></c>')
precision_sheet = precision_sheet.replace('</sheetData>', '<row r="7"><c r="AF7" t="s"><v>3</v></c><c r="AH7"><v>2</v></c></row><row r="8"><c r="AF8" t="s"><v>4</v></c><c r="AH8" t="s"><v>5</v></c></row></sheetData>')

def precision_archive(path, worksheet):
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, 'w') as book:
        book.writestr('xl/workbook.xml', metadata)
        book.writestr('xl/_rels/workbook.xml.rels', relations)
        book.writestr('xl/sharedStrings.xml', precision_strings)
        book.writestr('xl/worksheets/sheet7.xml', worksheet)
        book.writestr('xl/worksheets/sheet23.xml', reason_sheet)
    with zipfile.ZipFile(path, 'w') as source:
        source.writestr('XP_Z12-012_Annexe_A_2026_V1.5_VF.xlsx', buffer.getvalue())
    return hashlib.sha256(path.read_bytes()).hexdigest()

precision_zip = work / 'precision-synthetic.zip'
precision_digest = precision_archive(precision_zip, precision_sheet)
precision_output = work / 'precision.json'
subprocess.run([sys.executable, str(importer), str(precision_zip), precision_digest, str(work / 'precision-lists.json'),
                '--currency-precision-output', str(precision_output), '--currency-valid-from', '2026-11-15', '--currency-valid-until', '2027-05-15'], check=True, timeout=30)
precision = json.loads(precision_output.read_text(encoding='utf-8'))
if precision['minorUnits'] != {'JPY': 0, 'USD': 2} or precision['sourceArchiveSha256'] != precision_digest or precision['schemaVersion'] != 2 or precision['validFrom'] != '2026-11-15' or precision['validUntilExclusive'] != '2027-05-15':
    raise RuntimeError('Currency precision extraction did not preserve the minor units or N.A. semantics')
conflict_zip = work / 'precision-conflict.zip'
conflict_digest = precision_archive(conflict_zip, precision_sheet.replace('</sheetData>', '<row r="9"><c r="AF9" t="s"><v>2</v></c><c r="AH9"><v>2</v></c></row></sheetData>'))
conflict = subprocess.run([sys.executable, str(importer), str(conflict_zip), conflict_digest, str(work / 'conflict-lists.json'),
                           '--currency-precision-output', str(work / 'conflict-precision.json'), '--currency-valid-from', '2026-11-15', '--currency-valid-until', '2027-05-15'], capture_output=True, timeout=30)
if conflict.returncode == 0 or (work / 'conflict-lists.json').exists() or (work / 'conflict-precision.json').exists():
    raise RuntimeError('Conflicting minor units were not rejected')
missing_interval = subprocess.run([sys.executable, str(importer), str(precision_zip), precision_digest, str(work / 'undated-lists.json'),
                                   '--currency-precision-output', str(work / 'undated-precision.json')], capture_output=True, timeout=30)
if missing_interval.returncode == 0 or (work / 'undated-lists.json').exists() or (work / 'undated-precision.json').exists():
    raise RuntimeError('Undated currency precision descriptor was not rejected')
invalid_interval = subprocess.run([sys.executable, str(importer), str(precision_zip), precision_digest, str(work / 'bad-date-lists.json'),
                                   '--currency-precision-output', str(work / 'bad-date-precision.json'), '--currency-valid-from', '2027-05-15',
                                   '--currency-valid-until', '2026-11-15'], capture_output=True, timeout=30)
if invalid_interval.returncode == 0 or (work / 'bad-date-lists.json').exists() or (work / 'bad-date-precision.json').exists():
    raise RuntimeError('A reversed currency precision interval was not rejected')
print('Private code-list importer exercised with synthetic data.')
