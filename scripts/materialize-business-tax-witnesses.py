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
UDT = '{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}'
CBC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
CAC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
PROFILES = ('en16931-cii','en16931-ubl-invoice','en16931-ubl-creditnote',
            'xrechnung-cii','xrechnung-ubl-invoice','xrechnung-ubl-creditnote',
            'zugferd-basic-wl','zugferd-basic','zugferd-comfort')

def select_profile(seed, profile):
    if not profile.startswith(('en16931-', 'xrechnung-')): return seed
    identity = 'urn:cen.eu:en16931:2017' if profile.startswith('en16931-') else 'urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0'
    if '-ubl-' in profile:
        seed.find(CBC+'CustomizationID').text = identity
    else:
        seed.find(RSM+'ExchangedDocumentContext/'+RAM+'GuidelineSpecifiedDocumentContextParameter/'+RAM+'ID').text = identity
    return seed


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
            if number == '01': tax.find(RAM+'CategoryCode').text = 'E' if category != 'E' else 'Z'
            elif number == '05': line_tax.find(RAM+'RateApplicablePercent').text = '5'
            elif number == '08': tax.find(RAM+'BasisAmount').text = '102.00'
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


def decimal_case(seed, syntax, number, outcome):
    doc = copy.deepcopy(seed)
    if syntax == 'cii':
        transaction = doc.find(RSM+'SupplyChainTradeTransaction')
        settlement = transaction.find(RAM+'ApplicableHeaderTradeSettlement')
        sums = settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
        tax = settlement.find(RAM+'ApplicableTradeTax')
        line = transaction.find(RAM+'IncludedSupplyChainTradeLineItem/'+RAM+'SpecifiedLineTradeSettlement/'+RAM+'SpecifiedTradeSettlementLineMonetarySummation')
        targets = {'09':sums.find(RAM+'LineTotalAmount'), '12':sums.find(RAM+'TaxBasisTotalAmount'),
                   '13':sums.find(RAM+'TaxTotalAmount'), '14':sums.find(RAM+'GrandTotalAmount'),
                   '18':sums.find(RAM+'DuePayableAmount'), '19':tax.find(RAM+'BasisAmount'),
                   '20':tax.find(RAM+'CalculatedAmount'), '23':line.find(RAM+'LineTotalAmount') if line is not None else None}
    else:
        sums = doc.find(CAC+'LegalMonetaryTotal'); total = doc.find(CAC+'TaxTotal'); tax = total.find(CAC+'TaxSubtotal')
        line = doc.find(CAC+'InvoiceLine')
        if line is None: line = doc.find(CAC+'CreditNoteLine')
        targets = {'09':sums.find(CBC+'LineExtensionAmount'), '12':sums.find(CBC+'TaxExclusiveAmount'),
                   '13':total.find(CBC+'TaxAmount'), '14':sums.find(CBC+'TaxInclusiveAmount'),
                   '18':sums.find(CBC+'PayableAmount'), '19':tax.find(CBC+'TaxableAmount'),
                   '20':tax.find(CBC+'TaxAmount'), '23':line.find(CBC+'LineExtensionAmount')}
    node = targets[number]
    if node is None or node.text is None: raise ValueError('seed lacks decimal context '+number)
    if outcome == 'error': node.text = node.text + (('1' if syntax == 'cii' else '0') if '.' in node.text else '.001')
    return doc


def multi_rate_case(seed, syntax, outcome):
    doc = copy.deepcopy(seed)
    if syntax == 'cii':
        transaction = doc.find(RSM+'SupplyChainTradeTransaction')
        line = transaction.find(RAM+'IncludedSupplyChainTradeLineItem'); second = copy.deepcopy(line)
        second.find(RAM+'AssociatedDocumentLineDocument/'+RAM+'LineID').text = '2'
        second.find(RAM+'SpecifiedLineTradeAgreement/'+RAM+'NetPriceProductTradePrice/'+RAM+'ChargeAmount').text = '50.00'
        line_settlement = second.find(RAM+'SpecifiedLineTradeSettlement')
        line_settlement.find(RAM+'ApplicableTradeTax/'+RAM+'RateApplicablePercent').text = '7'
        line_settlement.find(RAM+'SpecifiedTradeSettlementLineMonetarySummation/'+RAM+'LineTotalAmount').text = '50.00'
        transaction.insert(list(transaction).index(line)+1,second)
        settlement = transaction.find(RAM+'ApplicableHeaderTradeSettlement'); tax = settlement.find(RAM+'ApplicableTradeTax'); second_tax = copy.deepcopy(tax)
        second_tax.find(RAM+'RateApplicablePercent').text = '7'; second_tax.find(RAM+'BasisAmount').text = '51.00' if outcome == 'error' else '50.00'
        second_tax.find(RAM+'CalculatedAmount').text = '3.50'; settlement.insert(list(settlement).index(tax)+1,second_tax)
        sums = settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
        for tag,value in [('LineTotalAmount','150.00'),('TaxBasisTotalAmount','150.00'),('TaxTotalAmount','22.50'),('GrandTotalAmount','172.50'),('DuePayableAmount','172.50')]: sums.find(RAM+tag).text = value
    else:
        line = doc.find(CAC+'InvoiceLine')
        if line is None: line = doc.find(CAC+'CreditNoteLine')
        second = copy.deepcopy(line); second.find(CBC+'ID').text = '2'; second.find(CBC+'LineExtensionAmount').text = '50.00'
        second.find(CAC+'Price/'+CBC+'PriceAmount').text = '50.00'
        second.find(CAC+'Item/'+CAC+'ClassifiedTaxCategory/'+CBC+'Percent').text = '7'
        doc.insert(list(doc).index(line)+1,second)
        total = doc.find(CAC+'TaxTotal'); tax = total.find(CAC+'TaxSubtotal'); second_tax = copy.deepcopy(tax)
        second_tax.find(CAC+'TaxCategory/'+CBC+'Percent').text = '7'; second_tax.find(CBC+'TaxableAmount').text = '51.00' if outcome == 'error' else '50.00'
        second_tax.find(CBC+'TaxAmount').text = '3.50'; total.append(second_tax); total.find(CBC+'TaxAmount').text = '22.50'
        sums = doc.find(CAC+'LegalMonetaryTotal')
        for tag,value in [('LineExtensionAmount','150.00'),('TaxExclusiveAmount','150.00'),('TaxInclusiveAmount','172.50'),('PayableAmount','172.50')]: sums.find(CBC+tag).text = value
    return doc


def arithmetic_case(seed, syntax, number, outcome):
    doc = copy.deepcopy(seed)
    if syntax == 'cii':
        settlement = doc.find(RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeSettlement')
        sums = settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
        node = sums.find(RAM+('TaxBasisTotalAmount' if number == '13' else 'TaxTotalAmount'))
    else:
        node = doc.find(CAC+'LegalMonetaryTotal/'+CBC+'TaxExclusiveAmount') if number == '13' else doc.find(CAC+'TaxTotal/'+CBC+'TaxAmount')
    if node is None: raise ValueError('seed lacks arithmetic target '+number)
    if outcome == 'error': node.text = '101.00' if number == '13' else '20.00'
    return doc


def adjustment_case(seed, syntax, charge, outcome):
    doc = copy.deepcopy(seed); basis = '110.00' if charge else '90.00'; tax_amount = '20.90' if charge else '17.10'; gross = '130.90' if charge else '107.10'
    if syntax == 'cii':
        settlement = doc.find(RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeSettlement')
        tax = settlement.find(RAM+'ApplicableTradeTax'); tax.find(RAM+'BasisAmount').text = basis; tax.find(RAM+'CalculatedAmount').text = tax_amount
        adjustment = ET.Element(RAM+'SpecifiedTradeAllowanceCharge'); indicator = ET.SubElement(adjustment,RAM+'ChargeIndicator')
        ET.SubElement(indicator,UDT+'Indicator').text = 'true' if charge else 'false'
        ET.SubElement(adjustment,RAM+'ActualAmount').text = '10.00'; ET.SubElement(adjustment,RAM+'Reason').text = 'Example adjustment'
        category = ET.SubElement(adjustment,RAM+'CategoryTradeTax')
        for tag,value in [('TypeCode','VAT'),('CategoryCode','S'),('RateApplicablePercent','19')]: ET.SubElement(category,RAM+tag).text = value
        terms = settlement.find(RAM+'SpecifiedTradePaymentTerms'); sums = settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
        settlement.insert(list(settlement).index(terms if terms is not None else sums),adjustment)
        total = ET.Element(RAM+('ChargeTotalAmount' if charge else 'AllowanceTotalAmount')); total.text = '11.00' if outcome == 'error' else '10.00'
        sums.insert(list(sums).index(sums.find(RAM+'TaxBasisTotalAmount')),total)
        for tag,value in [('TaxBasisTotalAmount',basis),('TaxTotalAmount',tax_amount),('GrandTotalAmount',gross),('DuePayableAmount',gross)]: sums.find(RAM+tag).text = value
    else:
        total = doc.find(CAC+'TaxTotal'); subtotal = total.find(CAC+'TaxSubtotal'); subtotal.find(CBC+'TaxableAmount').text = basis; subtotal.find(CBC+'TaxAmount').text = tax_amount; total.find(CBC+'TaxAmount').text = tax_amount
        adjustment = ET.Element(CAC+'AllowanceCharge'); ET.SubElement(adjustment,CBC+'ChargeIndicator').text = 'true' if charge else 'false'
        ET.SubElement(adjustment,CBC+'AllowanceChargeReason').text = 'Example adjustment'; ET.SubElement(adjustment,CBC+'Amount',{'currencyID':'EUR'}).text = '10.00'
        category = ET.SubElement(adjustment,CAC+'TaxCategory'); ET.SubElement(category,CBC+'ID').text = 'S'; ET.SubElement(category,CBC+'Percent').text = '19'
        scheme = ET.SubElement(category,CAC+'TaxScheme'); ET.SubElement(scheme,CBC+'ID').text = 'VAT'
        doc.insert(list(doc).index(total),adjustment)
        sums = doc.find(CAC+'LegalMonetaryTotal'); node = ET.Element(CBC+('ChargeTotalAmount' if charge else 'AllowanceTotalAmount'),{'currencyID':'EUR'}); node.text = '11.00' if outcome == 'error' else '10.00'
        sums.insert(list(sums).index(sums.find(CBC+'PayableAmount')),node)
        for tag,value in [('TaxExclusiveAmount',basis),('TaxInclusiveAmount',gross),('PayableAmount',gross)]: sums.find(CBC+tag).text = value
    return doc


def main():
    for profile in PROFILES:
        syntax = 'ubl' if '-ubl-' in profile else 'cii'
        folder = ROOT/profile/'rule-complex'
        seed_file = folder/'BR-S-09-success.xml'
        if not seed_file.exists(): continue
        seed = select_profile(ET.parse(seed_file).getroot(), profile)
        has_line = (seed.find(RSM+'SupplyChainTradeTransaction/'+RAM+'IncludedSupplyChainTradeLineItem') is not None if syntax == 'cii'
                    else seed.find(CAC+'InvoiceLine') is not None or seed.find(CAC+'CreditNoteLine') is not None)
        source_file = next(INV.glob(profile+'-source-runtime-*.json'))
        source = json.loads(source_file.read_text())
        rows = source.get('rule_ids',source.get('cen_rule_ids',[])) + source.get('xrechnung_rule_ids',[])
        rule_ids = {row['id']:row for row in rows}
        overrides = {x['rule_id']:x['level'] for x in source.get('scenario',{}).get('report_level_overrides',[])}
        manifest_path = folder/'manifest.json'; manifest = json.loads(manifest_path.read_text())
        new_cases = []
        for category in ('AE','E','Z'):
            if not has_line: continue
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
        for number in ('09','12','13','14','18','19','20','23'):
            if number in ('09','23') and not has_line: continue
            rule_id = 'BR-DEC-'+number; info = rule_ids.get(rule_id)
            if not info or not info.get('runtime'): continue
            severity = (overrides.get(rule_id) or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
            for outcome in ('success','error'):
                document = decimal_case(seed,syntax,number,outcome)
                xsd_first = profile.startswith('en16931-ubl-') and number == '13' and outcome == 'error'
                if xsd_first:
                    # The pinned 1.3.17 selector addresses a child of the simple-content
                    # TaxAmount. Only a deliberately XSD-invalid child can activate it.
                    amount = document.find(CAC+'TaxTotal/'+CBC+'TaxAmount')
                    amount.set('currencyID', '')
                    ET.SubElement(amount, CBC+'DocumentCurrencyCode')
                xml = ET.tostring(document,encoding='utf-8',xml_declaration=True)
                name = rule_id+'-precision-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,
                    'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                    'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),
                    'seed':str(seed_file),'verified':False,'qualification':'The relevant amount exists in both cases; the negative adds a third decimal digit; CII changes the numeric value to violate rounding. Outcomes and XSD validity remain unverified.'})
                if xsd_first:
                    new_cases[-1]['expectedStage'] = 'xsd'
                    new_cases[-1]['qualification'] = 'The original currency selector requires an XSD-invalid TaxAmount child; CI must establish the schema stop and directly observe this exact assertion in the pinned stylesheet.'
        info = rule_ids.get('BR-S-08')
        if has_line and info and info.get('runtime'):
            severity = (overrides.get('BR-S-08') or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
            for outcome in ('success','error'):
                xml = ET.tostring(multi_rate_case(seed,syntax,outcome),encoding='utf-8',xml_declaration=True)
                name = 'BR-S-08-multi-rate-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':'BR-S-08',
                    'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                    'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),
                    'seed':str(seed_file),'verified':False,'qualification':'Two standard-rated invoice lines and VAT breakdowns at 19% and 7%; the negative changes only the second taxable base. Target, other rules and XSD remain unverified.'})
        for number in ('13','14'):
            if number == '13' and not has_line: continue
            rule_id = 'BR-CO-'+number; info = rule_ids.get(rule_id)
            if not info or not info.get('runtime'): continue
            severity = (overrides.get(rule_id) or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
            for outcome in ('success','error'):
                xml = ET.tostring(arithmetic_case(seed,syntax,number,outcome),encoding='utf-8',xml_declaration=True)
                name = rule_id+'-arithmetic-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,
                    'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                    'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),
                    'seed':str(seed_file),'verified':False,'qualification':'Full invoice has a line and a VAT subtotal; negative changes the relevant total by one euro. XSD and rule outcomes remain unverified.'})
        for number in ('11','12'):
            if not has_line: continue
            rule_id = 'BR-CO-'+number; info = rule_ids.get(rule_id)
            if not info or not info.get('runtime'): continue
            severity = (overrides.get(rule_id) or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
            for outcome in ('success','error'):
                xml = ET.tostring(adjustment_case(seed,syntax,number == '12',outcome),encoding='utf-8',xml_declaration=True)
                name = rule_id+'-adjustment-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,
                    'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                    'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),
                    'seed':str(seed_file),'verified':False,'qualification':'Document-level adjustment and total are present; negative changes the corresponding total by one euro. XSD and rule outcomes remain unverified.'})
        paths = {x['path'] for x in new_cases}
        manifest['cases'] = [x for x in manifest['cases'] if x['path'] not in paths] + new_cases
        manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')

    # EXTENDED uses distinct IDs and a tolerance proportional to contributing lines.
    profile = 'zugferd-extended'; folder = ROOT/profile/'rule-complex'
    seed_file = folder/'BR-FXEXT-S-09b-success.xml'; seed = ET.parse(seed_file).getroot()
    source_file = next(INV.glob(profile+'-source-runtime-*.json')); source = json.loads(source_file.read_text())
    rows = source.get('rule_ids',source.get('cen_rule_ids',[])); rule_ids = {row['id']:row for row in rows}
    manifest_path = folder/'manifest.json'; manifest = json.loads(manifest_path.read_text()); new_cases = []
    for rule_id in ('BR-FXEXT-S-08ini','BR-FXEXT-S-08rev'):
        info = rule_ids.get(rule_id)
        if not info or not info.get('runtime'): continue
        severity = (info['runtime'][0].get('severity') or 'warning').replace('fatal','error')
        for outcome in ('success','error'):
            xml = ET.tostring(multi_rate_case(seed,'cii',outcome),encoding='utf-8',xml_declaration=True)
            name = rule_id+'-multi-rate-'+outcome+'.xml'; (folder/name).write_bytes(xml)
            new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,
                'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',{}).get('sha256'),
                'seed':str(seed_file),'verified':False,'qualification':'Two standard-rated lines and tax breakdowns at 19% and 7%; negative changes the second taxable base by one euro, beyond the per-line tolerance. XSD and rule outcomes remain unverified.'})
    rule_id = 'BR-FXEXT-CO-13'; info = rule_ids.get(rule_id)
    if info and info.get('runtime'):
        severity = (info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
        for outcome in ('success','error'):
            xml = ET.tostring(arithmetic_case(seed,'cii','13',outcome),encoding='utf-8',xml_declaration=True)
            name = rule_id+'-arithmetic-'+outcome+'.xml'; (folder/name).write_bytes(xml)
            new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,
                'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',{}).get('sha256'),
                'seed':str(seed_file),'verified':False,'qualification':'Line and total exist; negative changes tax-exclusive total by one euro, exceeding tolerance. XSD and rule outcomes remain unverified.'})
    for number in ('11','12'):
        rule_id = 'BR-FXEXT-CO-'+number; info = rule_ids.get(rule_id)
        if not info or not info.get('runtime'): continue
        severity = (info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
        for outcome in ('success','error'):
            xml = ET.tostring(adjustment_case(seed,'cii',number == '12',outcome),encoding='utf-8',xml_declaration=True)
            name = rule_id+'-adjustment-'+outcome+'.xml'; (folder/name).write_bytes(xml)
            new_cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,
                'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome == 'error' else None,
                'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',{}).get('sha256'),
                'seed':str(seed_file),'verified':False,'qualification':'An explicit document-level adjustment activates the assertion; negative changes its total by one euro, beyond tolerance. XSD and outcomes remain unverified.'})
    paths = {x['path'] for x in new_cases}
    manifest['cases'] = [x for x in manifest['cases'] if x['path'] not in paths] + new_cases
    manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')

if __name__ == '__main__': main()
