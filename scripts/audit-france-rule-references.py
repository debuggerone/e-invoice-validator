#!/usr/bin/env python3
"""Inventory rule identifiers and candidate implementation references without exporting annex text.

This is a navigation aid only: string matches do not establish rule coverage or conformance.
The private annex and generated report remain under the project's ignored var directory.
"""
import argparse
import io
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
NS = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
RULE = re.compile(r'\bBR-FR-(?:[A-Z]+-)*\d+\b')


def rule_texts(workbook):
    """Extract normalized rule descriptions for comparison only; never export their text."""
    strings = ET.fromstring(bounded_read(workbook, 'xl/sharedStrings.xml', 60_000_000))
    shared = [''.join(item.text or '' for item in entry.iter(NS + 't')) for entry in strings]
    rules = {}
    ambiguous = set()
    for number in (4, 5, 20):
        sheet = ET.fromstring(bounded_read(workbook, f'xl/worksheets/sheet{number}.xml', 80_000_000))
        for row in sheet.iter(NS + 'row'):
            fields = {}
            for cell in row.iter(NS + 'c'):
                value = cell.find(NS + 'v')
                match = re.match(r'^([A-Z]+)', cell.get('r', ''))
                if value is None or match is None:
                    continue
                if cell.get('t') == 's':
                    index = int(value.text)
                    if index < 0 or index >= len(shared):
                        raise ValueError('Invalid shared-string index')
                    text = shared[index]
                else:
                    text = value.text or ''
                fields[match.group(1)] = text
            identifier = fields.get('A', '').strip()
            if not RULE.fullmatch(identifier):
                continue
            description = re.sub(r'\s+', ' ', fields.get('D', '')).strip()
            if identifier in rules and rules[identifier] != description:
                ambiguous.add(identifier)
            rules[identifier] = description
    return rules, ambiguous


def bounded_read(archive, name, maximum):
    info = archive.getinfo(name)
    if info.file_size > maximum or info.compress_size > maximum:
        raise ValueError('Archive member exceeds its size limit')
    return archive.read(info)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('annex', type=Path)
    parser.add_argument('fnfe_archive', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    private_root = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(private_root) or output == private_root or output.exists():
        raise ValueError('Output must be a new path below project-local var/')
    for path in (args.annex, args.fnfe_archive):
        if path.is_symlink() or not path.is_file() or path.stat().st_size > 200_000_000:
            raise ValueError('Invalid input archive')
    with zipfile.ZipFile(args.annex) as annex:
        workbooks = [i.filename for i in annex.infolist() if i.filename.endswith('Annexe_A_2026_V1.5_VF.xlsx')]
        if len(workbooks) != 1:
            raise ValueError('Annex workbook missing or ambiguous')
        with zipfile.ZipFile(io.BytesIO(bounded_read(annex, workbooks[0], 80_000_000))) as workbook:
            current_rules, current_ambiguous = rule_texts(workbook)
            strings = ET.fromstring(bounded_read(workbook, 'xl/sharedStrings.xml', 60_000_000))
            shared = [''.join(item.text or '' for item in entry.iter(NS + 't')) for entry in strings]
            requirements = {}
            for label, number in [('invoice', 4), ('chorus-pro', 5), ('cdar', 20)]:
                sheet = ET.fromstring(bounded_read(workbook, f'xl/worksheets/sheet{number}.xml', 80_000_000))
                ids = set()
                for cell in sheet.iter(NS + 'c'):
                    value = cell.find(NS + 'v')
                    if cell.get('t') == 's' and value is not None:
                        index = int(value.text)
                        if index < 0 or index >= len(shared):
                            raise ValueError('Invalid shared-string index')
                        ids.update(RULE.findall(shared[index]))
                requirements[label] = sorted(ids)

    references = {}
    for path in sorted((ROOT / 'src/EInvoice.SDK/France').glob('*.cs')):
        for rule in set(RULE.findall(path.read_text(encoding='utf-8'))):
            references.setdefault(rule, []).append(str(path.relative_to(ROOT)))
    with zipfile.ZipFile(args.fnfe_archive) as source:
        historical_workbooks = [i.filename for i in source.infolist() if i.filename.endswith('Annexe_A_2026_V1.4_VF.xlsx')]
        if len(historical_workbooks) != 1:
            raise ValueError('Historical annex workbook missing or ambiguous')
        with zipfile.ZipFile(io.BytesIO(bounded_read(source, historical_workbooks[0], 80_000_000))) as workbook:
            historical_rules, historical_ambiguous = rule_texts(workbook)
        for entry in source.infolist():
            if '/schematron/' not in entry.filename.lower() or not entry.filename.endswith('.sch'):
                continue
            data = bounded_read(source, entry.filename, 16_000_000).decode('utf-8-sig')
            for rule in set(RULE.findall(data)):
                references.setdefault(rule, []).append('FNFE:' + entry.filename.split('/FNFE_RFE_INVOICE/', 1)[-1])

    report = {'scope': 'identifier references and normalized description comparison only; semantic implementation and tests require manual review', 'groups': {}}
    for group, ids in requirements.items():
        def change(rule):
            if rule in current_ambiguous or rule in historical_ambiguous:
                return 'ambiguous'
            if rule not in current_rules:
                return 'not-a-rule-row'
            if rule not in historical_rules:
                return 'added'
            return 'unchanged-text' if current_rules[rule] == historical_rules[rule] else 'changed-text'
        report['groups'][group] = [{'rule': rule, 'textChange': change(rule),
                                    'candidateReferences': sorted(references.get(rule, [])), 'reviewed': False} for rule in ids]
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('x', encoding='utf-8') as stream:
        json.dump(report, stream, indent=2, ensure_ascii=False)
        stream.write('\n')


if __name__ == '__main__':
    main()
