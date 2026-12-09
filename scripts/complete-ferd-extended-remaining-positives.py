#!/usr/bin/env python3
"""Complete specific EXTENDED positive contexts identified in CI run 48259993065."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET

root=Path('tests/Conformance/generated/zugferd-extended')
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
rules={'FX-SCH-A-'+x for x in ('000383','000962','000967','001009','001010','001143')}
for manifest_path in (root/'rule-structure/manifest.json',root/'codelist-static/manifest.json'):
    manifest=json.loads(manifest_path.read_text());changed=False
    for case in manifest['cases']:
        rule=case.get('expectedRule')
        if rule not in rules or case.get('expectedRuleOutcome')!='success':continue
        path=manifest_path.parent/case['path'];data=path.read_bytes()
        if hashlib.sha256(data).hexdigest()!=case['sha256']:raise ValueError('Candidate hash mismatch: '+str(path))
        tree=ET.fromstring(data)
        if rule in ('FX-SCH-A-000383','FX-SCH-A-000962'):
            for adjustment in tree.iter(ram+'SpecifiedFinancialAdjustment'):
                amount=adjustment.find(ram+'ActualAmount')
                if amount is not None:amount.text='0.00'
        elif rule=='FX-SCH-A-000967':
            for charge in tree.iter(ram+'SpecifiedLogisticsServiceCharge'):
                amount=charge.find(ram+'AppliedAmount')
                if amount is not None:amount.text='0.00'
                for tax in charge.findall(ram+'AppliedTradeTax'):
                    if tax.find(ram+'TypeCode') is None:tax.insert(0,ET.Element(ram+'TypeCode'))
                    tax.find(ram+'TypeCode').text='VAT'
                    if tax.find(ram+'CategoryCode') is None:
                        reason=tax.find(ram+'ExemptionReasonCode');node=ET.Element(ram+'CategoryCode');node.text='S'
                        tax.insert(list(tax).index(reason) if reason is not None else len(tax),node)
                    if tax.find(ram+'RateApplicablePercent') is None:ET.SubElement(tax,ram+'RateApplicablePercent').text='19'
        elif rule in ('FX-SCH-A-001009','FX-SCH-A-001010'):
            for exchange in tree.iter(ram+'TaxApplicableTradeCurrencyExchange'):
                for name,value in (('SourceCurrencyCode','EUR'),('TargetCurrencyCode','USD')):
                    node=exchange.find(ram+name)
                    if node is not None:node.text=value
        else:
            # The original 001143 context selects the line amount whose currency
            # equals the document's VAT accounting currency.
            for line_sum in tree.iter(ram+'SpecifiedTradeSettlementLineMonetarySummation'):
                for amount in line_sum.findall(ram+'TaxTotalAmount'):amount.set('currencyID','USD')
            for settlement in tree.iter(ram+'ApplicableHeaderTradeSettlement'):
                currency=settlement.find(ram+'TaxCurrencyCode')
                if currency is None or currency.text!='USD':continue
                summary=settlement.find(ram+'SpecifiedTradeSettlementHeaderMonetarySummation')
                if summary is None:continue
                amounts=summary.findall(ram+'TaxTotalAmount')
                if not any(n.get('currencyID')=='USD' for n in amounts):
                    amount=ET.Element(ram+'TaxTotalAmount',{'currencyID':'USD'});amount.text='19.00'
                    anchor=summary.find(ram+'GrandTotalAmount');summary.insert(list(summary).index(anchor),amount)
        output=ET.tostring(tree,encoding='utf-8',xml_declaration=True)
        if output!=data:
            path.write_bytes(output);case['sha256']=hashlib.sha256(output).hexdigest();changed=True
            case['qualification']='Positive context completed from the profile rules and schema; actual rule and independent validation remain subject to CI.'
    if changed:manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
