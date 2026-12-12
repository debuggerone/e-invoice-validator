#!/usr/bin/env python3
"""Extract non-exhaustive candidate lists from the pinned FNFE 1.4 archive into var/."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
COMMIT = '97ba0f3d4ef2abed5780e9490d5c3a2be832ab1d'
ARCHIVE_HASH = '8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467'
SOURCE = 'https://github.com/fnfempe/France_RFE/archive/' + COMMIT + '.zip'
WORKBOOK = ('France_RFE-' + COMMIT + '/FNFE_RFE_INVOICE/Z.notes_&_docs/'
            'XP_Z12_012_Annex/XP_Z12-012_Annexe_A_2026_V1.4_VF.xlsx')
NS = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
REL_NS = '{http://schemas.openxmlformats.org/officeDocument/2006/relationships}'
PACKAGE_REL_NS = '{http://schemas.openxmlformats.org/package/2006/relationships}'
COLUMNS = {'R': 'unit', 'U': 'noteSubject', 'AA': 'country', 'AF': 'currency'}
EXPECTED_COUNTS = {'unit': 2162, 'noteSubject': 401, 'country': 251, 'currency': 178}


def member(archive, name, limit):
    matches = [item for item in archive.infolist() if item.filename == name]
    if len(matches) != 1 or matches[0].file_size > limit or matches[0].compress_size > limit or (matches[0].external_attr >> 16) & 0o170000 == 0o120000:
        raise ValueError('Missing, duplicate, linked or oversized source member')
    data = archive.read(matches[0])
    if b'<!DOCTYPE' in data.upper() or b'<!ENTITY' in data.upper():
        raise ValueError('DTD and entity declarations are prohibited')
    return data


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
    if len(snapshot) > 200_000_000 or hashlib.sha256(snapshot).hexdigest() != ARCHIVE_HASH:
        raise ValueError('FNFE 1.4 archive identity mismatch')
    with zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        infos = source.infolist()
        if len(infos) > 20_000 or sum(i.file_size for i in infos) > 256_000_000:
            raise ValueError('Archive exceeds extraction limits')
        workbook_bytes = member(source, WORKBOOK, 50_000_000)
    with zipfile.ZipFile(io.BytesIO(workbook_bytes)) as workbook:
        if len(workbook.infolist()) > 10_000 or sum(i.file_size for i in workbook.infolist()) > 256_000_000:
            raise ValueError('Workbook exceeds extraction limits')
        metadata = ET.fromstring(member(workbook, 'xl/workbook.xml', 10_000_000))
        relationships = ET.fromstring(member(workbook, 'xl/_rels/workbook.xml.rels', 10_000_000))
        sheets = [s for s in metadata.iter(NS + 'sheet') if s.get('name') == 'Codelists for XML Fx - 15 05 26']
        if len(sheets) != 1:
            raise ValueError('Missing or duplicate 1.4 code-list sheet')
        relation_id = sheets[0].get(REL_NS + 'id')
        links = [r for r in relationships.iter(PACKAGE_REL_NS + 'Relationship') if r.get('Id') == relation_id]
        if len(links) != 1 or links[0].get('Target') != 'worksheets/sheet7.xml' or links[0].get('TargetMode') not in (None, 'Internal'):
            raise ValueError('Unexpected 1.4 code-list sheet mapping')
        shared = ET.fromstring(member(workbook, 'xl/sharedStrings.xml', 60_000_000))
        strings = [''.join(t.text or '' for t in item.iter(NS + 't')) for item in shared]
        sheet = ET.fromstring(member(workbook, 'xl/worksheets/sheet7.xml', 80_000_000))
        lists = {name: set() for name in COLUMNS.values()}
        seen = set()
        for cell in sheet.iter(NS + 'c'):
            reference = cell.get('r', '')
            match = re.fullmatch(r'([A-Z]+)([1-9][0-9]*)', reference)
            if match is None or reference in seen:
                raise ValueError('Invalid or duplicate worksheet cell reference')
            seen.add(reference)
            if match[1] not in COLUMNS or int(match[2]) < 6:
                continue
            if cell.find(NS + 'f') is not None or cell.get('t', 'n') not in ('n', 's'):
                raise ValueError('Unsupported code-list cell')
            value = cell.find(NS + 'v')
            if value is None or value.text is None:
                if cell.get('t') == 's': raise ValueError('Missing shared-string index')
                continue
            if cell.get('t') == 's':
                if not value.text.isascii() or not value.text.isdigit() or int(value.text) >= len(strings):
                    raise ValueError('Invalid shared-string index')
                code = strings[int(value.text)].strip()
            else:
                code = value.text.strip()
            if not code:
                continue
            if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._/+:-]{0,127}', code):
                raise ValueError('Unexpected code-list value in column ' + match[1])
            lists[COLUMNS[match[1]]].add(code)
        if {name: len(values) for name, values in lists.items()} != EXPECTED_COUNTS:
            raise ValueError('Unexpected 1.4 code-list inventory')
    # Workbook membership is not proof of exhaustive, applicable ISO/UNECE lists.
    # In particular the country column includes special values 1A and XI.
    descriptor = {'schemaVersion': 1, 'standard': 'afnor-xp-z12-012', 'version': '1.4',
                  'sourceArchiveSha256': ARCHIVE_HASH,
                  'lists': {name: {'source': SOURCE, 'values': sorted(values), 'complete': False}
                            for name, values in lists.items()}}
    raw = (json.dumps(descriptor, ensure_ascii=False, indent=2) + '\n').encode('utf-8')
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('xb') as stream:
        stream.write(raw)
    print('Prepared non-exhaustive 1.4 candidate lists. Independently protect descriptor SHA-256:', hashlib.sha256(raw).hexdigest())
    print('All lists are marked incomplete; absence from them cannot establish a violation.')


if __name__ == '__main__':
    main()
