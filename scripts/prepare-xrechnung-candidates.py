#!/usr/bin/env python3
"""Create synthetic XRechnung candidates from the committed EN 16931 drafts.

These are hypotheses for later native replay, not official fixtures or coverage evidence.
The script never downloads a rule package or executes a validator.
"""
import argparse
import hashlib
from xrechnung_fixture_context import materialize_examples
import json
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
GENERATED = ROOT / 'tests/Conformance/generated'
XR = 'urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0'
PROCESS = 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'
CBC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
RAM = '{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
RSM = '{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'


def write_case(directory, name, tree, expected):
    path = directory / name
    tree.write(path, encoding='utf-8', xml_declaration=True)
    target = {'invalid-currency.xml': 'BR-CL-04', 'incorrect-payable.xml': 'BR-CO-16', 'incorrect-tax-total.xml': 'BR-CO-14', 'incorrect-line-total.xml': 'BR-CO-10', 'missing-seller-name.xml': 'BR-06', 'missing-buyer-name.xml': 'BR-07', 'invalid-country.xml':'BR-CL-14', 'invalid-unit.xml':'BR-CL-23', 'invalid-amount-currency.xml':'BR-CL-03', 'invalid-tax-currency.xml':'BR-CL-05', 'invalid-note-subject.xml':'BR-CL-08'}.get(name)
    return dict(path=name, expectedValid=expected, expectedRule=target,
                expectedSeverity='error' if target else None,
                xmlSha256=hashlib.sha256(path.read_bytes()).hexdigest())


def write_manifest(directory, syntax, cases, provenance):
    data = dict(standard='XRechnung', version='3.0.2', syntax=syntax,
                status='unverified', provenance=provenance,
                note='Expectations are hypotheses. Native XSD, rule ID, severity and reference replay remain outstanding.', cases=cases)
    (directory / 'manifest.json').write_text(json.dumps(data, indent=2) + '\n', encoding='utf-8')


def ubl(suffix, syntax):
    source = GENERATED / ('en16931-ubl-' + suffix)
    directory = GENERATED / ('xrechnung-ubl-' + suffix)
    directory.mkdir(parents=True, exist_ok=True)
    manifest = json.loads((source / 'manifest.json').read_text(encoding='utf-8'))
    cases = []
    for case in manifest['cases']:
        tree = ET.parse(source / case['path'])
        root = tree.getroot()
        root.find(CBC + 'CustomizationID').text = XR
        root.find(CBC + 'ProfileID').text = PROCESS
        expected = case['expectedValid'] and case['path'] != 'missing-buyer-reference.xml'
        cases.append(write_case(directory, case['path'], tree, expected))
    write_manifest(directory, syntax, cases, 'Adapted from committed EN 16931 UBL candidates derived from ConnectingEurope validation-1.3.17 BIS3_Invoice_positive.XML (Git blob e30c9071bef01f9a1bc08d994501280c43fb68b8); EUPL-1.2. Not official XRechnung fixtures.')


def cii():
    source = ROOT / 'tests/fixtures/en16931-cii/reference-candidate.xml'
    directory = GENERATED / 'xrechnung-cii'
    directory.mkdir(parents=True, exist_ok=True)
    cases = []
    for name in ('baseline.xml', 'invalid-currency.xml', 'missing-seller-name.xml', 'incorrect-tax-total.xml',
                 'missing-buyer-name.xml', 'missing-invoice-id.xml', 'incorrect-payable.xml', 'incorrect-line-total.xml', 'invalid-country.xml', 'invalid-unit.xml'):
        tree = ET.parse(source)
        root = tree.getroot()
        context = root.find(RSM + 'ExchangedDocumentContext')
        context.find(RAM + 'GuidelineSpecifiedDocumentContextParameter/' + RAM + 'ID').text = XR
        process = ET.Element(RAM + 'BusinessProcessSpecifiedDocumentContextParameter')
        ET.SubElement(process, RAM + 'ID').text = PROCESS
        context.insert(0, process)
        if name == 'invalid-currency.xml':
            root.find('.//' + RAM + 'InvoiceCurrencyCode').text = 'ZZZ'
        elif name == 'missing-seller-name.xml':
            seller = root.find('.//' + RAM + 'SellerTradeParty')
            seller.remove(seller.find(RAM + 'Name'))
        elif name == 'incorrect-tax-total.xml':
            root.find('.//' + RAM + 'TaxTotalAmount').text = '99.00'
        elif name == 'missing-buyer-name.xml':
            buyer = root.find('.//' + RAM + 'BuyerTradeParty')
            buyer.remove(buyer.find(RAM + 'Name'))
        elif name == 'missing-invoice-id.xml':
            document = root.find(RSM + 'ExchangedDocument')
            document.remove(document.find(RAM + 'ID'))
        elif name == 'incorrect-payable.xml':
            root.find('.//' + RAM + 'DuePayableAmount').text = '0.00'
        elif name == 'incorrect-line-total.xml':
            line = root.find('.//' + RAM + 'SpecifiedTradeSettlementLineMonetarySummation')
            line.find(RAM + 'LineTotalAmount').text = '1.00'
        elif name == 'invalid-country.xml':
            root.find('.//' + RAM + 'SellerTradeParty/' + RAM + 'PostalTradeAddress/' + RAM + 'CountryID').text='ZZ'
        elif name == 'invalid-unit.xml':
            root.find('.//' + RAM + 'BilledQuantity').set('unitCode','ZZZZ')
        cases.append(write_case(directory, name, tree, name == 'baseline.xml'))
    write_manifest(directory, 'CII', cases, 'Synthetic adaptations of the project-authored EN 16931 CII candidate; not official XRechnung fixtures.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--resources", type=Path, default=ROOT/"var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31/resources",
                        help="Resources from the extracted pinned KoSIT package")
    args = parser.parse_args()
    ubl('invoice', 'UBL Invoice')
    ubl('creditnote', 'UBL CreditNote')
    cii()
    materialize_examples(args.resources)
