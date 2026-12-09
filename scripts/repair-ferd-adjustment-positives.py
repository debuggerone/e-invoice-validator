#!/usr/bin/env python3
"""Complete non-target allowance/charge fields for observed FeRD positive contexts."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';udt='{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}'
rules={'FX-SCH-A-'+x for x in ('000186','000390','000391','000520','000523','000601','000604','000969','000971','000973','000974','000976','000978')}
for profile in ('zugferd-basic-wl','zugferd-basic','zugferd-comfort','zugferd-extended'):
 for manifest_path in (Path('tests/Conformance/generated')/profile).glob('*/manifest.json'):
  m=json.loads(manifest_path.read_text());modified=False
  for case in m.get('cases',[]):
   if case.get('expectedRule') not in rules or case.get('expectedRuleOutcome')!='success':continue
   path=manifest_path.parent/case['path'];raw=path.read_bytes()
   if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch')
   doc=ET.fromstring(raw);settle=doc.find('.//'+ram+'ApplicableHeaderTradeSettlement');adjust=settle.find(ram+'SpecifiedTradeAllowanceCharge');summary=settle.find(ram+'SpecifiedTradeSettlementHeaderMonetarySummation')
   if adjust is None or summary is None:continue
   amount=adjust.find(ram+'ActualAmount');indicator=adjust.find(ram+'ChargeIndicator/'+udt+'Indicator');category=adjust.find(ram+'CategoryTradeTax')
   if amount is None or indicator is None:continue
   amount.text='0.00'
   if category is None:category=ET.SubElement(adjust,ram+'CategoryTradeTax')
   reason=adjust.find(ram+'Reason')
   if reason is None:reason=ET.Element(ram+'Reason');reason.text='Example adjustment';adjust.insert(list(adjust).index(category),reason)
   typ=category.find(ram+'TypeCode')
   if typ is None:typ=ET.Element(ram+'TypeCode');category.insert(0,typ)
   typ.text='VAT'
   cat=category.find(ram+'CategoryCode')
   if cat is None:
    cat=ET.Element(ram+'CategoryCode');before={'ExemptionReasonCode','TaxPointDate','DueDateTypeCode','RateApplicablePercent'};idx=next((i for i,n in enumerate(category) if n.tag.startswith(ram) and n.tag[len(ram):] in before),len(category));category.insert(idx,cat)
   cat.text='S'
   rate=category.find(ram+'RateApplicablePercent')
   if rate is None:rate=ET.SubElement(category,ram+'RateApplicablePercent')
   rate.text='19'
   totalname='ChargeTotalAmount' if indicator.text=='true' else 'AllowanceTotalAmount';total=summary.find(ram+totalname)
   if total is None:
    total=ET.Element(ram+totalname);before={'AllowanceTotalAmount','TaxBasisTotalAmount','TaxTotalAmount','GrandTotalAmount','DuePayableAmount'} if totalname=='ChargeTotalAmount' else {'TaxBasisTotalAmount','TaxTotalAmount','GrandTotalAmount','DuePayableAmount'};index=next((i for i,n in enumerate(summary) if n.tag.startswith(ram) and n.tag[len(ram):] in before),len(summary));summary.insert(index,total)
   total.text='0.00';raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(raw);case['sha256']=hashlib.sha256(raw).hexdigest();modified=True
  if modified:manifest_path.write_text(json.dumps(m,indent=2)+'\n')
