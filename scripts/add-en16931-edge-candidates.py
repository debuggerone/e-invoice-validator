#!/usr/bin/env python3
"""Extend unverified synthetic UBL drafts with business-rule edge candidates."""
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1] / 'tests/Conformance/generated'
CAC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
CBC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'

def remove_seller_name(doc):
    entity=doc.find(CAC+'AccountingSupplierParty/'+CAC+'Party/'+CAC+'PartyLegalEntity')
    entity.remove(entity.find(CBC+'RegistrationName'))

def invalid_unit(doc):
    quantity=doc.find('.//'+CBC+'InvoicedQuantity')
    if quantity is None: quantity=doc.find('.//'+CBC+'CreditedQuantity')
    quantity.set('unitCode','ZZZZ')

def invalid_tax_currency(doc):
    current=doc.find(CBC+'DocumentCurrencyCode')
    other=ET.Element(CBC+'TaxCurrencyCode')
    other.text='ZZZ'
    doc.insert(list(doc).index(current)+1,other)

def incorrect_line_total(doc):
    line=doc.find(CAC+'InvoiceLine')
    if line is None: line=doc.find(CAC+'CreditNoteLine')
    line.find(CBC+'LineExtensionAmount').text='1.00'


def produce(folder):
    root = ROOT / folder
    manifest_path = root / 'manifest.json'
    manifest = json.loads(manifest_path.read_text(encoding='utf-8'))
    operations = {
        'incorrect-payable.xml': lambda doc: setattr(doc.find(CAC+'LegalMonetaryTotal/'+CBC+'PayableAmount'), 'text', '0.00'),
        'incorrect-tax-total.xml': lambda doc: setattr(doc.find(CAC+'TaxTotal/'+CBC+'TaxAmount'), 'text', '0.00'),
        'missing-seller-name.xml': remove_seller_name,
        'invalid-tax-category.xml': lambda doc: setattr(doc.find(CAC+'TaxTotal/'+CAC+'TaxSubtotal/'+CAC+'TaxCategory/'+CBC+'ID'), 'text', 'ZZZ'),
        'invalid-country.xml': lambda doc: setattr(doc.find(CAC+'AccountingSupplierParty/'+CAC+'Party/'+CAC+'PostalAddress/'+CAC+'Country/'+CBC+'IdentificationCode'), 'text', 'ZZ'),
        'invalid-unit.xml': invalid_unit,
        'invalid-amount-currency.xml': lambda doc: doc.find(CAC+'LegalMonetaryTotal/'+CBC+'PayableAmount').set('currencyID','ZZZ'),
        'invalid-tax-currency.xml': invalid_tax_currency,
        'incorrect-line-total.xml': incorrect_line_total,
        'invalid-note-subject.xml': lambda doc: setattr(doc.find(CBC+'Note'), 'text', '#123#Test note'),
    }
    cases = {case['path']: case for case in manifest['cases']}
    for name, operation in operations.items():
        tree = ET.parse(root / 'baseline.xml')
        operation(tree.getroot())
        path = root / name
        tree.write(path, encoding='utf-8', xml_declaration=True)
        target = {'incorrect-payable.xml': 'BR-CO-16', 'incorrect-tax-total.xml': 'BR-CO-14', 'missing-seller-name.xml': 'BR-06', 'invalid-country.xml':'BR-CL-14', 'invalid-unit.xml':'BR-CL-23', 'invalid-amount-currency.xml':'BR-CL-03', 'invalid-tax-currency.xml':'BR-CL-05', 'incorrect-line-total.xml':'BR-CO-10', 'invalid-note-subject.xml':'BR-CL-08'}.get(name)
        cases[name] = dict(path=name, expectedValid=False, expectedRule=target, expectedSeverity='error' if target else None, verified=False,
                           xmlSha256=hashlib.sha256(path.read_bytes()).hexdigest())
    manifest['cases'] = list(cases.values())
    manifest_path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False)+'\n', encoding='utf-8')


if __name__ == '__main__':
    produce('en16931-ubl-invoice')
    produce('en16931-ubl-creditnote')
