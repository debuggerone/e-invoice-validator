#!/usr/bin/env python3
"""Extract candidate CDAR reason lists from the pinned FNFE 1.4 archive into var/."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import runpy
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
# Reuse the reporting importer's pinned archive, bounded reads and workbook path.
SHARED = runpy.run_path(str(ROOT / 'scripts' / 'prepare-france-reporting-14-codelists.py'))
NS = SHARED['NS']
COLUMNS = {'I': 'status213Emission', 'J': 'status213Reception', 'K': 'status210B2b',
           'L': 'status207', 'M': 'status206', 'N': 'status208', 'O': 'status221',
           'P': 'status501', 'Q': 'status200', 'R': 'status210B2g'}
EXPECTED = {'status213Emission': 12, 'status213Reception': 11, 'status210B2b': 13,
            'status207': 25, 'status206': 13, 'status208': 7, 'status221': 1,
            'status501': 10, 'status200': 1, 'status210B2g': 21}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    var = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new file below project-local var/')
    if args.archive.is_symlink() or not args.archive.is_file() or args.archive.stat().st_size > 200_000_000:
        raise ValueError('Invalid source archive')
    snapshot = args.archive.read_bytes()
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != SHARED['ARCHIVE_HASH']:
        raise ValueError('FNFE 1.4 archive identity mismatch')
    member = SHARED['member']
    with zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        if len(source.infolist()) > 20_000 or sum(i.file_size for i in source.infolist()) > 256_000_000:
            raise ValueError('Source archive exceeds extraction limits')
        workbook_bytes = member(source, SHARED['WORKBOOK'], 50_000_000)
    with zipfile.ZipFile(io.BytesIO(workbook_bytes)) as workbook:
        if len(workbook.infolist()) > 10_000 or sum(i.file_size for i in workbook.infolist()) > 256_000_000:
            raise ValueError('Workbook exceeds extraction limits')
        metadata = ET.fromstring(member(workbook, 'xl/workbook.xml', 10_000_000))
        relations = ET.fromstring(member(workbook, 'xl/_rels/workbook.xml.rels', 10_000_000))
        sheets = [s for s in metadata.iter(NS + 'sheet') if s.get('name') == 'Tableau des motifs de STATUTS']
        if len(sheets) != 1:
            raise ValueError('Missing or duplicate 1.4 reason sheet')
        relation_id = sheets[0].get(SHARED['REL_NS'] + 'id')
        links = [r for r in relations.iter(SHARED['PACKAGE_REL_NS'] + 'Relationship') if r.get('Id') == relation_id]
        if len(links) != 1 or links[0].get('Target') != 'worksheets/sheet23.xml' or links[0].get('TargetMode') not in (None, 'Internal'):
            raise ValueError('Unexpected 1.4 reason-sheet mapping')
        shared = ET.fromstring(member(workbook, 'xl/sharedStrings.xml', 60_000_000))
        strings = [''.join(t.text or '' for t in entry.iter(NS + 't')) for entry in shared]
        sheet = ET.fromstring(member(workbook, 'xl/worksheets/sheet23.xml', 80_000_000))
        lists = {name: set() for name in COLUMNS.values()}
        seen = set()
        for row in sheet.iter(NS + 'row'):
            cells = {}
            for cell in row.iter(NS + 'c'):
                reference = cell.get('r', '')
                match = re.fullmatch(r'([A-Z]+)([1-9][0-9]*)', reference)
                if match is None or reference in seen:
                    raise ValueError('Invalid or duplicate worksheet cell')
                seen.add(reference)
                if int(match[2]) < 2 or match[1] not in COLUMNS.keys() | {'A'}:
                    continue
                if cell.find(NS + 'f') is not None or cell.get('t', 'n') not in ('n', 's'):
                    raise ValueError('Unsupported reason table cell')
                value = cell.find(NS + 'v')
                if value is None or value.text is None:
                    if cell.get('t') == 's': raise ValueError('Missing shared-string index')
                    continue
                if cell.get('t') == 's':
                    if not value.text.isascii() or not value.text.isdigit() or int(value.text) >= len(strings):
                        raise ValueError('Invalid shared-string index')
                    cells[match[1]] = strings[int(value.text)].strip()
                else:
                    cells[match[1]] = value.text.strip()
            code = cells.get('A', '')
            if not code:
                continue
            if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._/+:-]{0,127}', code):
                raise ValueError('Invalid reason code')
            for column, name in COLUMNS.items():
                marker = cells.get(column, '')
                if marker not in ('', 'X'):
                    raise ValueError('Invalid reason membership marker')
                if marker == 'X': lists[name].add(code)
    if {name: len(values) for name, values in lists.items()} != EXPECTED:
        raise ValueError('Unexpected 1.4 reason-list inventory')
    # Extraction does not establish completeness or legal applicability.
    descriptor = {'schemaVersion': 1, 'standard': 'afnor-xp-z12-012-cdar-reasons', 'version': '1.4',
                  'sourceArchiveSha256': SHARED['ARCHIVE_HASH'], 'lists': {
                      name: {'source': SHARED['SOURCE'], 'values': sorted(values), 'complete': False}
                      for name, values in lists.items()}}
    raw = (json.dumps(descriptor, ensure_ascii=False, indent=2) + '\n').encode('utf-8')
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('xb') as stream: stream.write(raw)
    print('Prepared candidate 1.4 CDAR reason lists. Independently protect descriptor SHA-256:', hashlib.sha256(raw).hexdigest())


if __name__ == '__main__':
    main()
