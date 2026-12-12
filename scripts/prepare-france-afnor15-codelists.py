#!/usr/bin/env python3
"""Extract selected AFNOR 1.5 code lists from a user-provided ZIP into ignored var/."""
import argparse
import datetime
import hashlib
import io
import json
from pathlib import Path
import re
import zipfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
NS = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
COLUMNS = {'invoiceType': 'B', 'paymentMeans': 'F', 'chargeReason': 'J', 'allowanceReason': 'N',
           'unit': 'R', 'noteSubject': 'U', 'country': 'AA', 'currency': 'AF',
           'referenceType': 'AJ', 'itemIdentifierScheme': 'AM', 'partyIdentifierScheme': 'AQ',
           'endpointScheme': 'AW', 'vatExemption': 'AZ', 'attachmentMime': 'BI', 'vatCategory': 'BK',
           'taxType': 'BR', 'dateFormat': 'BV', 'lineReason': 'BZ', 'nonVatTaxType': 'CC',
           'characteristic': 'CK', 'lineStatus': 'CO', 'language': 'CS', 'transportMode': 'CV',
           'priceSpecification': 'CZ'}
REASON_COLUMNS = {'I': 'cdarReason213Emission', 'J': 'cdarReason213Reception', 'K': 'cdarReason210B2B',
                  'L': 'cdarReason207', 'M': 'cdarReason206', 'N': 'cdarReason208',
                  'O': 'cdarReason221', 'P': 'cdarReason501', 'Q': 'cdarReason200', 'R': 'cdarReason210B2G'}
REL_NS = '{http://schemas.openxmlformats.org/officeDocument/2006/relationships}'
PACKAGE_REL_NS = '{http://schemas.openxmlformats.org/package/2006/relationships}'


def member(archive, name, limit):
    matches = [item for item in archive.infolist() if item.filename == name]
    if len(matches) != 1 or matches[0].file_size > limit or matches[0].compress_size > limit or (matches[0].external_attr >> 16) & 0o170000 == 0o120000:
        raise ValueError('Missing, duplicate, linked or oversized workbook member')
    data = archive.read(matches[0])
    if b'<!DOCTYPE' in data.upper() or b'<!ENTITY' in data.upper():
        raise ValueError('DTD and entity declarations are prohibited')
    return data


def checked_sheet(workbook, sheet_path, columns, first_row):
    sheet = ET.fromstring(member(workbook, sheet_path, 80_000_000))
    seen = set()
    for cell in sheet.iter(NS + 'c'):
        reference = cell.get('r', '')
        match = re.fullmatch(r'([A-Z]+)([1-9][0-9]*)', reference)
        if match is None or reference in seen:
            raise ValueError('Invalid or duplicate worksheet cell reference')
        seen.add(reference)
        if match[1] in columns and int(match[2]) >= first_row:
            if cell.find(NS + 'f') is not None or cell.get('t', 'n') not in ('n', 's'):
                raise ValueError('Unsupported code-list source cell')
            if cell.get('t') == 's' and cell.find(NS + 'v') is None:
                raise ValueError('Missing shared-string index')
    return sheet


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('expected_sha256', help='Independently trusted SHA-256 of the supplied ZIP')
    parser.add_argument('output', type=Path)
    parser.add_argument('--currency-precision-output', type=Path, help='Also write a separate minor-unit descriptor under var/')
    parser.add_argument('--currency-valid-from', help='Caller-verified inclusive applicability date (YYYY-MM-DD)')
    parser.add_argument('--currency-valid-until', help='Caller-verified exclusive applicability date (YYYY-MM-DD)')
    args = parser.parse_args()
    var = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new file below project-local var/')
    precision_output = args.currency_precision_output.resolve() if args.currency_precision_output else None
    if precision_output is not None and (not precision_output.is_relative_to(var) or precision_output == var or precision_output == output or precision_output.exists()):
        raise ValueError('Currency precision output must be a distinct new file below project-local var/')
    if (precision_output is None) != (args.currency_valid_from is None and args.currency_valid_until is None):
        raise ValueError('Currency precision output requires both caller-verified applicability dates')
    if precision_output is not None:
        try:
            valid_from = datetime.date.fromisoformat(args.currency_valid_from)
            valid_until = datetime.date.fromisoformat(args.currency_valid_until)
        except (TypeError, ValueError) as exc:
            raise ValueError('Invalid currency precision applicability dates') from exc
        if valid_from.isoformat() != args.currency_valid_from or valid_until.isoformat() != args.currency_valid_until or valid_from >= valid_until:
            raise ValueError('Currency precision applicability must be a nonempty ISO date interval')
    if not re.fullmatch('[a-fA-F0-9]{64}', args.expected_sha256) or args.archive.is_symlink() or not args.archive.is_file() or args.archive.stat().st_size > 200_000_000:
        raise ValueError('Invalid source archive or SHA-256')
    snapshot = args.archive.read_bytes()
    if len(snapshot) > 200_000_000:
        raise ValueError('Source ZIP exceeds the size limit')
    digest = hashlib.sha256(snapshot).hexdigest()
    if digest.lower() != args.expected_sha256.lower():
        raise ValueError('Source ZIP identity mismatch')
    with zipfile.ZipFile(io.BytesIO(snapshot)) as source:
        infos = source.infolist()
        if len(infos) > 20_000 or sum(i.file_size for i in infos) > 256_000_000:
            raise ValueError('Source archive exceeds limits')
        workbook_names = [i.filename for i in infos if i.filename.endswith('Annexe_A_2026_V1.5_VF.xlsx')]
        if len(workbook_names) != 1:
            raise ValueError('Expected exactly one AFNOR 1.5 annex A workbook')
        workbook_bytes = member(source, workbook_names[0], 50_000_000)
    with zipfile.ZipFile(io.BytesIO(workbook_bytes)) as workbook:
        if len(workbook.infolist()) > 10_000 or sum(i.file_size for i in workbook.infolist()) > 256_000_000:
            raise ValueError('Workbook exceeds limits')
        metadata = ET.fromstring(member(workbook, 'xl/workbook.xml', 10_000_000))
        relations = ET.fromstring(member(workbook, 'xl/_rels/workbook.xml.rels', 10_000_000))
        expected_sheets = {'Codelists for XML Fx - 15 11 26': 'worksheets/sheet7.xml',
                           'Tableau des motifs de STATUTS': 'worksheets/sheet23.xml'}
        for name, target in expected_sheets.items():
            matches = [s for s in metadata.iter(NS + 'sheet') if s.get('name') == name]
            if len(matches) != 1:
                raise ValueError('Missing or duplicate AFNOR code-list sheet')
            relation_id = matches[0].get(REL_NS + 'id')
            links = [r for r in relations.iter(PACKAGE_REL_NS + 'Relationship') if r.get('Id') == relation_id]
            if len(links) != 1 or links[0].get('Target') != target or links[0].get('TargetMode') not in (None, 'Internal'):
                raise ValueError('Unexpected AFNOR code-list sheet mapping')
        shared = ET.fromstring(member(workbook, 'xl/sharedStrings.xml', 60_000_000))
        strings = [''.join(t.text or '' for t in item.iter(NS + 't')) for item in shared]
        sheet = checked_sheet(workbook, 'xl/worksheets/sheet7.xml', set(COLUMNS.values()) | {'BE', 'AH'}, 6)
        minor_units = {}
        if precision_output is not None:
            for row in sheet.iter(NS + 'row'):
                cells = {}
                for cell in row.iter(NS + 'c'):
                    match = re.fullmatch(r'([A-Z]+)([0-9]+)', cell.get('r', ''))
                    value = cell.find(NS + 'v')
                    if match is None or int(match[2]) < 6 or match[1] not in ('AF', 'AH') or value is None or value.text is None:
                        continue
                    cells[match[1]] = (strings[int(value.text)] if cell.get('t') == 's' else value.text).strip()
                code = cells.get('AF')
                if not code:
                    continue
                if not re.fullmatch(r'[A-Z]{3}', code):
                    raise ValueError('Unexpected currency code in minor-unit table')
                unit = cells.get('AH')
                if unit not in ('N.A.', '0', '1', '2', '3', '4', '5', '6'):
                    raise ValueError('Missing or invalid currency minor unit')
                digits = None if unit == 'N.A.' else int(unit)
                if code in minor_units and minor_units[code] != digits:
                    raise ValueError('Conflicting currency minor units')
                minor_units[code] = digits
            minor_units = {code: digits for code, digits in minor_units.items() if digits is not None}
            if not minor_units:
                raise ValueError('Empty currency minor-unit table')
        lists = {name: set() for name in COLUMNS}
        lists.update({'taxDueDateTypeCii': set(), 'taxDueDateTypeUbl': set()})
        by_column = {col: name for name, col in COLUMNS.items()}
        for cell in sheet.iter(NS + 'c'):
            match = re.fullmatch(r'([A-Z]+)([0-9]+)', cell.get('r', ''))
            value = cell.find(NS + 'v')
            if match is None or value is None or value.text is None:
                continue
            row = int(match[2])
            special = 'taxDueDateTypeCii' if match[1] == 'BE' and 6 <= row <= 8 else 'taxDueDateTypeUbl' if match[1] == 'BE' and 13 <= row <= 15 else None
            if special is None and (match[1] not in by_column or row < 6):
                continue
            code = strings[int(value.text)] if cell.get('t') == 's' else value.text
            code = code.strip()
            if not code:
                continue
            # The VATEX column contains an explanatory note among its codes.
            if cell.get('r') == 'AZ58' and code.startswith('For each different value of VAT rate'):
                continue
            if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._/+:-]{0,127}', code):
                raise ValueError('Unexpected code-list value in column ' + match[1])
            lists[special or by_column[match[1]]].add(code)
        reasons = checked_sheet(workbook, 'xl/worksheets/sheet23.xml', set(REASON_COLUMNS) | {'A'}, 2)
        for name in set(REASON_COLUMNS.values()):
            lists[name] = set()
        for row in reasons.iter(NS + 'row'):
            cells = {}
            for cell in row.iter(NS + 'c'):
                match = re.fullmatch(r'([A-Z]+)([0-9]+)', cell.get('r', ''))
                value = cell.find(NS + 'v')
                if match is None or value is None or value.text is None or int(match[2]) < 2:
                    continue
                cells[match[1]] = (strings[int(value.text)] if cell.get('t') == 's' else value.text).strip()
            code = cells.get('A')
            if not code:
                continue
            for column, name in REASON_COLUMNS.items():
                marker = cells.get(column)
                if marker is None or marker == '':
                    continue
                if marker != 'X' or not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._/+:-]{0,127}', code):
                    raise ValueError('Unexpected CDAR reason table value')
                lists[name].add(code)
        lists['cdarReason213'] = lists['cdarReason213Emission'] | lists['cdarReason213Reception']
        # The reason table has columns only for these invoice statuses. Recording
        # them allows a trusted descriptor to distinguish an empty status list
        # from an older descriptor that did not import the table at all.
        lists['cdarReasonStatuses'] = {'200', '206', '207', '208', '210', '213', '221', '501'}
    if any(not values or len(values) > 10_000 for values in lists.values()):
        raise ValueError('Unexpected AFNOR code-list inventory')
    descriptor = {'schemaVersion': 1, 'standard': 'afnor-xp-z12-012', 'version': '1.5',
                  'sourceArchiveSha256': digest, 'lists': {name: sorted(values) for name, values in lists.items()}}
    raw = (json.dumps(descriptor, ensure_ascii=False, indent=2) + '\n').encode('utf-8')
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('xb') as stream:
        stream.write(raw)
    print('Prepared private code lists. Independently protect descriptor SHA-256:', hashlib.sha256(raw).hexdigest())
    if precision_output is not None:
        precision = {'schemaVersion': 2, 'standard': 'afnor-xp-z12-012-currency-precision', 'version': '1.5',
                     'sourceArchiveSha256': digest, 'validFrom': valid_from.isoformat(), 'validUntilExclusive': valid_until.isoformat(),
                     'minorUnits': dict(sorted(minor_units.items()))}
        precision_raw = (json.dumps(precision, ensure_ascii=False, indent=2) + '\n').encode('utf-8')
        precision_output.parent.mkdir(parents=True, exist_ok=True)
        with precision_output.open('xb') as stream:
            stream.write(precision_raw)
        print('Prepared private currency precision. Independently protect descriptor SHA-256:', hashlib.sha256(precision_raw).hexdigest())


if __name__ == '__main__':
    main()
