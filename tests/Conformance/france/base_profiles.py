#!/usr/bin/env python3
"""Exercise the published French EN 16931 CII and UBL rule packages."""
from pathlib import Path
from trusted_packages import run_cli
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

cli, work, archive = map(Path, sys.argv[1:])
failures = []
with zipfile.ZipFile(archive) as source:
    for syntax, ending in (('cii', 'FX_CII'), ('ubl', 'UBL')):
        suffix = (f'/Z.example/TEST/{syntax.upper()}/EN16931/'
                  f'UC1_F202500003_00-INV_20250701_EN16931_{ending}_Commentee.xml')
        matches = [name for name in source.namelist() if name.endswith(suffix)]
        if len(matches) != 1:
            failures.append(f'{syntax}: source example missing or ambiguous')
            continue
        root = ET.fromstring(source.read(matches[0]))
        invoice = work / f'base-{syntax}.xml'
        ET.ElementTree(root).write(invoice, encoding='utf-8', xml_declaration=True)
        if syntax == 'cii':
            process = next(item for item in root.iter() if item.tag.endswith('}BusinessProcessSpecifiedDocumentContextParameter'))
            process_id = next(item for item in process if item.tag.endswith('}ID'))
        else:
            process_id = next(item for item in root if item.tag.endswith('}ProfileID'))
        original_process = process_id.text
        process_id.text = 'INVALID'
        invalid_process = work / f'base-{syntax}-invalid-process.xml'
        ET.ElementTree(root).write(invalid_process, encoding='utf-8', xml_declaration=True)
        process_id.text = original_process
        container = next(item for item in root if item.tag.endswith('}ExchangedDocument')) if syntax == 'cii' else root
        identifier = next(item for item in container if item.tag.endswith('}ID'))
        container.remove(identifier)
        invalid = work / f'base-{syntax}-missing-id.xml'
        ET.ElementTree(root).write(invalid, encoding='utf-8', xml_declaration=True)
        for document, expected in ((invoice, 0), (invalid, 2)):
            result = run_cli(
                ['dotnet', str(cli), 'validate', str(work / f'base-{syntax}'), '1.4.0.04', str(document)],
                capture_output=True, timeout=90)
            if result.returncode != expected:
                failures.append(f'{syntax} {document.name}: expected {expected}, got {result.returncode}: '
                                f'{result.stderr.decode(errors="replace")[:1000]}')
        result = run_cli(
            ['dotnet', str(cli), 'validate', str(work / f'base-{syntax}'), '1.4.0.04', str(invalid_process)],
            capture_output=True, timeout=90)
        if result.returncode != 2 or b'BR-FR-08' not in result.stdout:
            failures.append(f'{syntax}: invalid business process did not trigger BR-FR-08')

if failures:
    raise SystemExit('\n'.join(failures))
print('French EN 16931 CII and UBL examples and invalid mutations passed.')
