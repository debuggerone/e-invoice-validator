#!/usr/bin/env python3
"""Expand synthetic ZUGFeRD BASIC, COMFORT and EXTENDED corpus candidates.

Uses the committed synthetic CII example as a starting point. Results must be
replayed against each exact official profile before any conformance claim.
"""
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

PROJECT = Path(__file__).resolve().parents[1]
BASE = PROJECT / 'tests/fixtures/en16931-cii/reference-candidate.xml'
ROOT = PROJECT / 'tests/Conformance/generated'
RSM = '{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
RAM = '{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
UDT = '{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}'
PROFILES = {
    'zugferd-basic': 'urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic',
    'zugferd-comfort': 'urn:cen.eu:en16931:2017',
    'zugferd-extended': 'urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended',
}


def change(doc, name):
    header = doc.find(RSM+'ExchangedDocument')
    settlement = doc.find('.//'+RAM+'ApplicableHeaderTradeSettlement')
    totals = settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
    if name == 'missing-invoice-id.xml': header.remove(header.find(RAM+'ID'))
    elif name == 'invalid-type-code.xml': header.find(RAM+'TypeCode').text = 'ZZZ'
    elif name == 'invalid-currency.xml': settlement.find(RAM+'InvoiceCurrencyCode').text = 'ZZZ'
    elif name == 'missing-seller-name.xml':
        seller=doc.find('.//'+RAM+'SellerTradeParty'); seller.remove(seller.find(RAM+'Name'))
    elif name == 'invalid-country.xml': doc.find('.//'+RAM+'SellerTradeParty/'+RAM+'PostalTradeAddress/'+RAM+'CountryID').text='ZZ'
    elif name == 'missing-grand-total.xml': totals.remove(totals.find(RAM+'GrandTotalAmount'))
    elif name == 'invalid-date.xml': header.find(RAM+'IssueDateTime/'+UDT+'DateTimeString').text='20261345'
    elif name == 'missing-due-payable.xml': totals.remove(totals.find(RAM+'DuePayableAmount'))
    elif name == 'incorrect-payable.xml': totals.find(RAM+'DuePayableAmount').text='1.00'
    elif name == 'incorrect-tax-total.xml': totals.find(RAM+'TaxTotalAmount').text='1.00'
    elif name == 'incorrect-line-total.xml': doc.find('.//'+RAM+'SpecifiedTradeSettlementLineMonetarySummation/'+RAM+'LineTotalAmount').text='1.00'
    elif name == 'invalid-tax-category.xml': settlement.find(RAM+'ApplicableTradeTax/'+RAM+'CategoryCode').text='ZZZ'
    elif name != 'positive.xml': raise ValueError('Unknown candidate: '+name)


def produce(folder, identity):
    directory=ROOT/folder
    path=directory/'manifest.json'
    manifest=json.loads(path.read_text(encoding='utf-8'))
    cases={case['path']: case for case in manifest['cases']}
    for name in ('incorrect-payable.xml','incorrect-tax-total.xml','incorrect-line-total.xml','invalid-tax-category.xml'):
        cases[name]=dict(path=name,expectedValid=False,expectedRule=None)
    for name, case in cases.items():
        tree=ET.parse(BASE)
        doc=tree.getroot()
        doc.find(RSM+'ExchangedDocumentContext/'+RAM+'GuidelineSpecifiedDocumentContextParameter/'+RAM+'ID').text=identity
        change(doc,name)
        target=directory/name
        tree.write(target,encoding='utf-8',xml_declaration=True)
        case['xmlSha256']=hashlib.sha256(target.read_bytes()).hexdigest()
    manifest['cases']=list(cases.values())
    manifest['provenance']='Synthetic mutations of a committed CII example; no official XML redistributed'
    manifest['status']='unverified'
    manifest['note']='Profile-specific validity, XSD and rule IDs require native replay against the pinned official assets.'
    path.write_text(json.dumps(manifest,indent=2,ensure_ascii=False)+'\n',encoding='utf-8')


if __name__ == '__main__':
    for folder, identity in PROFILES.items(): produce(folder,identity)
