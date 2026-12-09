#!/usr/bin/env python3
"""Complete non-target fields in observed FeRD tax code positive contexts."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
rules={'FX-SCH-A-000180','FX-SCH-A-000181','FX-SCH-A-000510','FX-SCH-A-000589'}
for profile in ('zugferd-basic-wl','zugferd-basic','zugferd-comfort'):
 for manifest_path in (Path('tests/Conformance/generated')/profile).glob('*/manifest.json'):
  m=json.loads(manifest_path.read_text());modified=False
  for case in m.get('cases',[]):
   rid=case.get('expectedRule')
   if rid not in rules or case.get('expectedRuleOutcome')!='success':continue
   path=manifest_path.parent/case['path'];raw=path.read_bytes()
   if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch')
   doc=ET.fromstring(raw);settle=doc.find('.//'+ram+'ApplicableHeaderTradeSettlement');tax=settle.find(ram+'ApplicableTradeTax');summary=settle.find(ram+'SpecifiedTradeSettlementHeaderMonetarySummation')
   if tax is None or summary is None:continue
   exempt=rid!='FX-SCH-A-000180';order=['CalculatedAmount','TypeCode','ExemptionReason','BasisAmount','CategoryCode','ExemptionReasonCode','DueDateTypeCode','RateApplicablePercent']
   for name,value in [('CalculatedAmount','0.00' if exempt else '19.00'),('TypeCode','VAT'),('BasisAmount','100.00'),('CategoryCode','E' if exempt else 'S'),('RateApplicablePercent','0' if exempt else '19')]:
    node=tax.find(ram+name)
    if node is None:
     node=ET.Element(ram+name);idx=next((i for i,n in enumerate(tax) if n.tag.startswith(ram) and n.tag[len(ram):] in order and order.index(n.tag[len(ram):])>order.index(name)),len(tax));tax.insert(idx,node)
    node.text=value
   if exempt:
    for node in doc.findall('.//'+ram+'SpecifiedLineTradeSettlement/'+ram+'ApplicableTradeTax'):
     category=node.find(ram+'CategoryCode');rate=node.find(ram+'RateApplicablePercent')
     if category is not None:category.text='E'
     if rate is not None:rate.text='0'
    for name,value in [('TaxTotalAmount','0.00'),('GrandTotalAmount','100.00'),('DuePayableAmount','100.00')]:
     node=summary.find(ram+name)
     if node is not None:node.text=value
   raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(raw);case['sha256']=hashlib.sha256(raw).hexdigest();modified=True
  if modified:manifest_path.write_text(json.dumps(m,indent=2)+'\n')
