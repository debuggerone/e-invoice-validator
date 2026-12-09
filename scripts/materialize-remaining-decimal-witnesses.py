#!/usr/bin/env python3
"""Materialize additional decimal precision rule candidates without running validation."""
import copy, hashlib, importlib.util, json
from xml.etree import ElementTree as ET
spec = importlib.util.spec_from_file_location('business_tax','scripts/materialize-business-tax-witnesses.py'); b = importlib.util.module_from_spec(spec); spec.loader.exec_module(b)
RAM,RSM,UDT,CAC,CBC = b.RAM,b.RSM,b.UDT,b.CAC,b.CBC


def construct(seed,syntax,number,outcome):
    charge = number in ('05','06','11','27','28')
    adjustment = number in ('01','02','05','06','10','11')
    doc = b.adjustment_case(seed,syntax,charge,'success') if adjustment else copy.deepcopy(seed)
    if syntax == 'cii':
        transaction = doc.find(RSM+'SupplyChainTradeTransaction'); settlement = transaction.find(RAM+'ApplicableHeaderTradeSettlement'); sums = settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
        if adjustment:
            group = settlement.find(RAM+'SpecifiedTradeAllowanceCharge')
            if number in ('02','06'):
                node = ET.Element(RAM+'BasisAmount'); node.text='100.00'; group.insert(list(group).index(group.find(RAM+'ActualAmount')),node)
            elif number in ('01','05'): node = group.find(RAM+'ActualAmount')
            else: node = sums.find(RAM+('ChargeTotalAmount' if charge else 'AllowanceTotalAmount'))
        elif number in ('16','17'):
            node = ET.Element(RAM+('TotalPrepaidAmount' if number == '16' else 'RoundingAmount')); node.text='0.00'
            anchor = sums.find(RAM+'DuePayableAmount') if number == '16' else sums.find(RAM+'GrandTotalAmount'); sums.insert(list(sums).index(anchor),node)
        elif number == '15':
            currency = ET.Element(RAM+'TaxCurrencyCode'); currency.text='USD'; settlement.insert(list(settlement).index(settlement.find(RAM+'InvoiceCurrencyCode')),currency)
            first = sums.find(RAM+'TaxTotalAmount'); node = copy.deepcopy(first); node.set('currencyID','USD'); sums.insert(list(sums).index(first)+1,node)
        else:
            line = transaction.find(RAM+'IncludedSupplyChainTradeLineItem'); line_settlement = line.find(RAM+'SpecifiedLineTradeSettlement')
            group = ET.Element(RAM+'SpecifiedTradeAllowanceCharge'); indicator = ET.SubElement(group,RAM+'ChargeIndicator'); ET.SubElement(indicator,UDT+'Indicator').text='true' if charge else 'false'
            basis = None
            if number in ('25','28'): basis = ET.SubElement(group,RAM+'BasisAmount'); basis.text='100.00'
            amount = ET.SubElement(group,RAM+'ActualAmount'); amount.text='0.00'; ET.SubElement(group,RAM+'Reason').text='Example line adjustment'
            line_settlement.insert(list(line_settlement).index(line_settlement.find(RAM+'SpecifiedTradeSettlementLineMonetarySummation')),group)
            node = basis if number in ('25','28') else amount
    else:
        sums = doc.find(CAC+'LegalMonetaryTotal')
        if adjustment:
            group = doc.find(CAC+'AllowanceCharge')
            if number in ('02','06'):
                node = ET.Element(CBC+'BaseAmount',{'currencyID':'EUR'}); node.text='100.00'; group.insert(list(group).index(group.find(CAC+'TaxCategory')),node)
            elif number in ('01','05'): node = group.find(CBC+'Amount')
            else: node = sums.find(CBC+('ChargeTotalAmount' if charge else 'AllowanceTotalAmount'))
        elif number in ('16','17'):
            node = ET.Element(CBC+('PrepaidAmount' if number == '16' else 'PayableRoundingAmount'),{'currencyID':'EUR'}); node.text='0.00'; sums.insert(list(sums).index(sums.find(CBC+'PayableAmount')),node)
        elif number == '15':
            currency = ET.Element(CBC+'TaxCurrencyCode'); currency.text='USD'; doc.insert(list(doc).index(doc.find(CBC+'DocumentCurrencyCode'))+1,currency)
            first = doc.find(CAC+'TaxTotal'); second = ET.Element(CAC+'TaxTotal'); node = ET.SubElement(second,CBC+'TaxAmount',{'currencyID':'USD'}); node.text='19.00'; doc.insert(list(doc).index(first)+1,second)
        else:
            line = doc.find(CAC+'InvoiceLine')
            if line is None: line = doc.find(CAC+'CreditNoteLine')
            group = ET.Element(CAC+'AllowanceCharge'); ET.SubElement(group,CBC+'ChargeIndicator').text='true' if charge else 'false'; ET.SubElement(group,CBC+'AllowanceChargeReason').text='Example line adjustment'
            amount = ET.SubElement(group,CBC+'Amount',{'currencyID':'EUR'}); amount.text='0.00'; basis = ET.SubElement(group,CBC+'BaseAmount',{'currencyID':'EUR'}); basis.text='100.00'
            line.insert(list(line).index(line.find(CAC+'Item')),group); node = basis if number in ('25','28') else amount
    if outcome == 'error': node.text = node.text + ('1' if syntax == 'cii' else '0')
    return doc


def main():
    for profile in tuple(x for x in b.PROFILES if x != 'zugferd-basic-wl')+('zugferd-extended',):
        syntax = 'ubl' if '-ubl-' in profile else 'cii'; folder = b.ROOT/profile/'rule-complex'; seed_file=folder/('BR-FXEXT-S-09b-success.xml' if profile=='zugferd-extended' else 'BR-S-09-success.xml'); seed=b.select_profile(ET.parse(seed_file).getroot(),profile)
        source_file=next(b.INV.glob(profile+'-source-runtime-*.json')); source=json.loads(source_file.read_text()); rows=source.get('rule_ids',source.get('cen_rule_ids',[]))+source.get('xrechnung_rule_ids',[]); by_id={x['id']:x for x in rows}
        overrides={x['rule_id']:x['level'] for x in source.get('scenario',{}).get('report_level_overrides',[])}; manifest_path=folder/'manifest.json'; manifest=json.loads(manifest_path.read_text()); cases=[]
        for number in ('01','02','05','06','10','11','15','16','17','24','25','27','28'):
            rule='BR-DEC-'+number; info=by_id.get(rule)
            if not info or not info.get('runtime'): continue
            severity=(overrides.get(rule) or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
            for outcome in ('success','error'):
                xml=ET.tostring(construct(seed,syntax,number,outcome),encoding='utf-8',xml_declaration=True); name=rule+'-active-precision-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome=='error' else None,
                    'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),'seed':str(seed_file),'verified':False,
                    'qualification':'Relevant amount is present; negative appends a third fractional digit; CII changes the numeric value to violate rounding. Assertion, schema and other diagnostics are unverified.'})
        paths={x['path'] for x in cases}; manifest['cases']=[x for x in manifest['cases'] if x['path'] not in paths]+cases; manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')

if __name__ == '__main__': main()
