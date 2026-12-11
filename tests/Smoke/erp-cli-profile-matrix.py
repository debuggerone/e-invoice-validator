#!/usr/bin/env python3
"""Check CLI issuance against operator-supplied profile rules and booked invoices."""
import decimal
import json
import os
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET

if len(sys.argv) != 4:
    raise SystemExit('Usage: erp-cli-profile-matrix.py <cli.dll> <worker> <matrix.json>')
cli, worker, matrix_path = sys.argv[1:]
matrix = json.loads(Path(matrix_path).read_text(encoding='utf-8'))
required = {f'{profile}-{kind}' for profile in ('xrechnung', 'peppol', 'zugferd') for kind in ('380', '381')}
if not isinstance(matrix, list) or {case.get('name') for case in matrix} != required or len(matrix) != len(required):
    raise SystemExit('Matrix must contain one invoice and credit note for each supported profile')
env = dict(os.environ, EINVOICE_VALIDATION_WORKER=worker)
for key in ('EINVOICE_IDEMPOTENCY_KEY', 'EINVOICE_IDEMPOTENCY_PATH', 'EINVOICE_IDEMPOTENCY_MODE',
            'EINVOICE_ACTIVATION_SCOPE', 'EINVOICE_ACTIVATION_METADATA_PATH', 'EINVOICE_ACTIVATION_SIGNATURE_PATH',
            'EINVOICE_ACTIVATION_KEY_PATH', 'EINVOICE_ACTIVATION_STATE_PATH'):
    env.pop(key, None)
namespaces = {
    'cbc': 'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2',
    'cac': 'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2',
    'rsm': 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100',
    'ram': 'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100',
}
for case in matrix:
    source = Path(case['invoice']).read_bytes()
    envelope = json.loads(source, parse_float=decimal.Decimal)
    document = envelope['document']
    expected_type = case['name'].rsplit('-', 1)[1]
    syntax = document['syntax']
    if envelope.get('calculate', False) or document['typeCode'] != expected_type or not document.get('id') or not document.get('customizationId') or document.get('totals', {}).get('payableAmount') is None:
        raise SystemExit(case['name'] + ': fixture must supply its identifier, type, profile and booked payable amount without calculation')
    if case['name'].startswith('zugferd-') and syntax != 'CrossIndustryInvoice':
        raise SystemExit(case['name'] + ': ZUGFeRD requires CII')
    if case['name'].startswith('peppol-') and syntax != ('UblInvoice' if expected_type == '380' else 'UblCreditNote'):
        raise SystemExit(case['name'] + ': Peppol BIS Billing requires the corresponding UBL syntax')
    customization = document['customizationId']
    if case['name'].startswith('xrechnung-') and customization != 'urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0':
        raise SystemExit(case['name'] + ': expected the XRechnung 3.0 guideline')
    if case['name'].startswith('peppol-') and (customization != 'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0' or
       document.get('processId') != 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'):
        raise SystemExit(case['name'] + ': expected Peppol BIS Billing 3 identifiers')
    if case['name'].startswith('zugferd-') and customization not in {
        'urn:factur-x.eu:1p0:minimum', 'urn:factur-x.eu:1p0:basicwl',
        'urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic', 'urn:cen.eu:en16931:2017',
        'urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended'}:
        raise SystemExit(case['name'] + ': expected a supported ZUGFeRD guideline')
    command = ['dotnet', cli, 'issue-xml', case['rulePackage'], case['ruleVersion'], '-', '-']
    result = subprocess.run(command, input=source, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=env, timeout=360, check=False)
    if result.returncode != 0 or json.loads(result.stderr).get('outcome') != 'valid':
        raise SystemExit(case['name'] + ': issuance or trusted profile validation failed: ' + result.stderr.decode('utf-8', 'replace'))
    root = ET.fromstring(result.stdout)
    if syntax == 'CrossIndustryInvoice':
        paths = ('./rsm:ExchangedDocument/ram:ID', './rsm:ExchangedDocument/ram:TypeCode',
                 './rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID',
                 './rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeSettlement/ram:SpecifiedTradeSettlementHeaderMonetarySummation/ram:DuePayableAmount')
    else:
        type_name = 'InvoiceTypeCode' if syntax == 'UblInvoice' else 'CreditNoteTypeCode'
        paths = ('./cbc:ID', './cbc:' + type_name, './cbc:CustomizationID', './cac:LegalMonetaryTotal/cbc:PayableAmount')
    identifier, type_code, profile, amount = [root.findtext(path, namespaces=namespaces) for path in paths]
    if identifier != document['id'] or type_code != expected_type or profile != document.get('customizationId') or amount is None or decimal.Decimal(amount) != decimal.Decimal(str(document['totals']['payableAmount'])):
        raise SystemExit(case['name'] + ': issued XML changed a booked value or profile identifier')
    if syntax == 'CrossIndustryInvoice':
        lines = root.findall('./rsm:SupplyChainTradeTransaction/ram:IncludedSupplyChainTradeLineItem', namespaces)
        id_path = './ram:AssociatedDocumentLineDocument/ram:LineID'
        amount_path = './ram:SpecifiedLineTradeSettlement/ram:SpecifiedTradeSettlementLineMonetarySummation/ram:LineTotalAmount'
    else:
        lines = root.findall('./cac:' + ('InvoiceLine' if syntax == 'UblInvoice' else 'CreditNoteLine'), namespaces)
        id_path, amount_path = './cbc:ID', './cbc:LineExtensionAmount'
    expected_lines = document.get('lines', [])
    if len(lines) != len(expected_lines):
        raise SystemExit(case['name'] + ': line count changed')
    for line, expected in zip(lines, expected_lines):
        line_id = line.findtext(id_path, namespaces=namespaces)
        line_amount = line.findtext(amount_path, namespaces=namespaces)
        if line_id != expected.get('id') or (expected.get('netAmount') is not None and
           (line_amount is None or decimal.Decimal(line_amount) != decimal.Decimal(str(expected['netAmount'])))):
            raise SystemExit(case['name'] + ': line identity or booked net amount changed')
print('CLI profile matrix passed using the supplied trusted packages and fixtures.')
