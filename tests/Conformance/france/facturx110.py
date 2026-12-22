#!/usr/bin/env python3
"""Replay five private Factur-X 1.10 examples and derived structural negatives in CI."""
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET

cli, work = map(Path, sys.argv[1:])
package = work / 'package'
results = []
for profile in ('minimum', 'basicwl', 'basic', 'en16931', 'extended'):
    source = work / 'examples' / (profile + '.xml')
    try:
        root = ET.fromstring(source.read_bytes())
        document = next(item for item in root if item.tag.endswith('}ExchangedDocument'))
        identifier = next(item for item in document if item.tag.endswith('}ID'))
        document.remove(identifier)
        negative = work / 'examples' / (profile + '-negative.xml')
        ET.ElementTree(root).write(negative, encoding='utf-8', xml_declaration=True)
        cases = [(source, 0, 'official'), (negative, 2, 'missing-id')]
        if profile == 'en16931':
            database = next((package / 'EN16931').rglob('*_codedb.xml'))
            lists = {group.get('id'): {code.get('value') for code in group} for group in ET.parse(database).getroot()}
            for key in ('5', '15', '16'):
                if not {'0249', '0250', '0251'} <= lists[key]:
                    raise ValueError('Missing ICD additions')
            if '9960' not in lists['17']:
                raise ValueError('Missing EAS 9960')
            for key in ('24', '31', '32'):
                if 'STN' not in lists[key] or 'STD' in lists[key]:
                    raise ValueError('Currency snapshot changed')
            for label, field, value, expected in (
                ('currency-stn', 'InvoiceCurrencyCode', 'STN', 0),
                ('currency-retired', 'InvoiceCurrencyCode', 'STD', 2),
                ('excess-precision', 'GrandTotalAmount', '23.540', 2),
            ):
                variant = ET.fromstring(source.read_bytes())
                for element in variant.iter():
                    if element.tag.endswith('}' + field):
                        element.text = value
                    if field == 'InvoiceCurrencyCode' and element.get('currencyID') == 'EUR':
                        element.set('currencyID', value)
                path = work / 'examples' / (label + '.xml')
                ET.ElementTree(variant).write(path, encoding='utf-8', xml_declaration=True)
                cases.append((path, expected, label))
        for path, expected, label in cases:
            process = subprocess.run(['dotnet', str(cli), 'validate', str(package), '2.6.0', str(path)],
                                     capture_output=True, timeout=120)
            result = {'profile': profile, 'case': label, 'expectedExit': expected, 'actualExit': process.returncode}
            if process.returncode != expected:
                try:
                    payload = json.loads(process.stdout)
                    result['outcome'] = payload.get('outcome')
                    result['rules'] = [x.get('Rule') or x.get('Stage') for x in payload.get('Issues', [])][:100]
                except (ValueError, AttributeError):
                    result['error'] = 'Validator did not return a readable result'
            results.append(result)
        if profile in ('basicwl', 'en16931', 'extended'):
            schema_negative = subprocess.run(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'france15'), str(negative), '--other-processing'],
                                             capture_output=True, timeout=120)
            negative_result = {'profile': profile, 'case': 'partial-france-schema-negative', 'expectedExit': 2, 'actualExit': schema_negative.returncode}
            try:
                payload = json.loads(schema_negative.stdout)
                if payload.get('Outcome') != 'rejected' or payload.get('Full15CoverageEstablished') is not False:
                    negative_result['error'] = 'Current Factur-X schema rejection was not preserved'
            except ValueError:
                negative_result['error'] = 'French composite did not return a readable result'
            results.append(negative_result)
            process = subprocess.run(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'france15'), str(source), '--other-processing'],
                                     capture_output=True, timeout=120)
            result = {'profile': profile, 'case': 'partial-france', 'expectedExit': 3, 'actualExit': process.returncode}
            if process.returncode != 3:
                try:
                    payload = json.loads(process.stdout)
                    if process.returncode == 2 and not payload.get('Full15CoverageEstablished', True):
                        result['expectedExit'] = 2
                except ValueError:
                    result['error'] = 'French composite did not return a readable result'
            else:
                payload = json.loads(process.stdout)
                if payload.get('Full15CoverageEstablished', True):
                    result['error'] = 'Partial French composite incorrectly claimed complete coverage'
            results.append(result)
    except (OSError, ValueError, StopIteration, ET.ParseError, subprocess.TimeoutExpired) as error:
        results.append({'profile': profile, 'case': 'setup', 'error': type(error).__name__})
report = work / 'summary.json'
report.write_text(json.dumps(results, indent=2) + '\n', encoding='utf-8')
failed = [item for item in results if item.get('actualExit') != item.get('expectedExit') or 'error' in item]
print('Factur-X 1.10 replay:', len(results), 'cases;', len(failed), 'failures')
if failed:
    raise SystemExit(1)
