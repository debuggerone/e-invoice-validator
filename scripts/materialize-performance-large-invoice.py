#!/usr/bin/env python3
"""Create a deterministic, project-authored many-line invoice under ignored var/."""
import copy
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
output = root / 'var/ci/performance/large-input'
output.mkdir(parents=True, exist_ok=True)
seed = root / 'tests/Conformance/generated/xrechnung-ubl-invoice/positive-complete.xml'
invoice = ET.parse(seed).getroot()
cbc = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
cac = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
line = invoice.find(cac + 'InvoiceLine')
if line is None or len(invoice.findall(cac + 'InvoiceLine')) != 1:
    raise ValueError('Expected the project-authored single-line seed')
line.find(cbc + 'LineExtensionAmount').text = '10.00'
line.find(cac + 'Price/' + cbc + 'PriceAmount').text = '10.00'
invoice.remove(line)
for number in range(1, 201):
    item = copy.deepcopy(line)
    item.find(cbc + 'ID').text = str(number)
    invoice.append(item)
invoice.find(cac + 'TaxTotal/' + cbc + 'TaxAmount').text = '500.00'
invoice.find(cac + 'TaxTotal/' + cac + 'TaxSubtotal/' + cbc + 'TaxableAmount').text = '2000.00'
invoice.find(cac + 'TaxTotal/' + cac + 'TaxSubtotal/' + cbc + 'TaxAmount').text = '500.00'
totals = invoice.find(cac + 'LegalMonetaryTotal')
for name, amount in [('LineExtensionAmount', '2000.00'), ('TaxExclusiveAmount', '2000.00'), ('TaxInclusiveAmount', '2500.00'), ('PayableAmount', '2500.00')]:
    totals.find(cbc + name).text = amount
content = ET.tostring(invoice, encoding='utf-8', xml_declaration=True)
path = output / 'invoice-200-lines.xml'
path.write_bytes(content)
(output / 'workload.json').write_text(json.dumps([str(path)], indent=2) + '\n', encoding='utf-8')
(output / 'provenance.json').write_text(json.dumps({'origin': str(seed.relative_to(root)), 'seedSha256': hashlib.sha256(seed.read_bytes()).hexdigest(), 'lines': 200, 'sha256': hashlib.sha256(content).hexdigest(), 'bytes': len(content)}, indent=2) + '\n', encoding='utf-8')
