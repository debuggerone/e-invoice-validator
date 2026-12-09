#!/usr/bin/env python3
"""Materialize independent category-tax hypotheses; performs no rule execution.

Uses project-authored rule-complex seeds and pinned per-profile rule inventories.
Positive cases activate the relevant category, rather than passing vacuously.
"""
import copy
import hashlib
import json
from pathlib import Path
from xml.etree import ElementTree as ET

ROOT = Path('tests/Conformance/generated')
INV = Path('docs/validation/inventories')
RAM = '{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
RSM = '{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
CBC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
CAC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
PROFILES = ('en16931-cii','en16931-ubl-invoice','en16931-ubl-creditnote',
            'xrechnung-cii','xrechnung-ubl-invoice','xrechnung-ubl-creditnote',
            'zugferd-basic','zugferd-comfort')


def make_case(seed, syntax, category, number, outcome):
    doc = copy.deepcopy(seed)
    if syntax == 'cii':
        transaction = doc.find(RSM+'SupplyChainTradeTransaction')
        line_tax = transaction.find(RAM+'IncludedSupplyChainTradeLineItem/'+RAM+'SpecifiedLineTradeSettlement/'+RAM+'ApplicableTradeTax')
        settlement = transaction.find(RAM+'ApplicableHeaderTradeSettlement')
        tax = settlement.find(RAM+'ApplicableTradeTax')
        line_tax.find(RAM+'CategoryCode').text = category
        line_tax.find(RAM+'RateApplicablePercent').text = '0'
        tax.find(RAM+'CategoryCode').text = category
        tax.find(RAM+'RateApplicablePercent').text = '0'
        tax.find(RAM+'CalculatedAmount').text = '0.00'
        sums = settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
        sums.find(RAM+'TaxTotalAmount').text = '0.00'
        for tag in ('GrandTotalAmount','DuePayableAmount'): sums.find(RAM+tag).text = '100.00'
        if category in ('AE','E'):
            tax.insert(list(tax).index(tax.find(RAM+'BasisAmount')), ET.Element(RAM+'ExemptionReason'))
            tax.find(RAM+'ExemptionReason').text = 'Example exemption reason'
        if outcome == 'error':
            if number == '01': settlement.remove(tax)
            elif number == '05': line_tax.find(RAM+'RateApplicablePercent').text = '5'
            elif number == '08': tax.find(RAM+'BasisAmount').text = '101.00'
            elif number == '09': tax.find(RAM+'CalculatedAmount').text = '1.00'
            elif number == '10': tax.remove(tax.find(RAM+'ExemptionReason'))
    else:
        line = doc.find(CAC+'InvoiceLine')
        if line is None: line = doc.find(CAC+'CreditNoteLine')
        line_tax = line.find(CAC+'Item/'+CAC+'ClassifiedTaxCategory')
        total = doc.find(CAC+'TaxTotal'); subtotal = total.find(CAC+'TaxSubtotal'); tax = subtotal.find(CAC+'TaxCategory')
        for node in (line_tax, tax):
            node.find(CBC+'ID').text = category
            node.find(CBC+'Percent').text = '0'
        subtotal.find(CBC+'TaxAmount').text = '0.00'; total.find(CBC+'TaxAmount').text = '0.00'
        legal = doc.find(CAC+'LegalMonetaryTotal')
        for tag in ('TaxInclusiveAmount','PayableAmount'): legal.find(CBC+tag).text = '100.00'
        if category in ('AE','E'):
            reason = ET.Element(CBC+'TaxExemptionReason'); reason.text = 'Example exemption reason'
            tax.insert(list(tax).index(tax.find(CAC+'TaxScheme')),reason)
        if outcome == 'error':
            if number == '01': total.remove(subtotal)
            elif number == '05': line_tax.find(CBC+'Percent').text = '5'
            elif number == '08': subtotal.find(CBC+'TaxableAmount').text = '101.00'
            elif number == '09': subtotal.find(CBC+'TaxAmount').text = '1.00'
            elif number == '10': tax.remove(tax.find(CBC+'TaxExemptionReason'))
    return doc


def main():
    for profile in PROFILES:
        syntax = 'ubl' if '-ubl-' in profile else 'cii'
        folder = ROOT/profile/'rule-complex'
        seed_file = folder/'BR-S-09-success.xml'
        if not seed_file.exists(): continue
        seed = ET.parse(seed_file).getroot()
        source_file = next(INV.glob(profile+'-source-runtime-*.json'))
        source = json.loads(source_file.read_text())
        rows = source.get('rule_ids',source.get('cen_rule_ids',[])) + source.get('xrechnung_rule_ids',[])
        rule_ids = {row['id']:row for row in rows}
        overrides = {x['rule_id']:x['level'] for x in source.get('scenario',{}).get('report_level_overrides',[])}
        manifest_path = folder/'manifest.json'; manifest = json.loads(manifest_path.read_text())
        new_cases = []
        for category in ('AE','E','Z'):
            for number in ('01','05','08','09','10'):
                if category == 'Z' and number == '10': continue
                rule_id = 'BR-'+category+'-'+number
                info = rule_ids.get(rule_id)
                if not info or not info.get('runtime'): continue
                severity = (overrides.get(rule_id) or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
                for outcome in ('success','error'):
                    xml = ET.tostring(make_case(seed,syntax,category,number,outcome),encoding='utf-8',xml_declaration=True)
                    name = rule_id+'-category-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                    new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,
                        'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                        'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),
                        'seed':str(seed_file),'verified':False,'qualification':'Independently authored category scenario. The target category occurs on an invoice line and VAT breakdown; the negative changes its target condition. XSD and all rule outcomes remain unverified.'})
        paths = {x['path'] for x in new_cases}
        manifest['cases'] = [x for x in manifest['cases'] if x['path'] not in paths] + new_cases
        manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')

if __name__ == '__main__': main()
