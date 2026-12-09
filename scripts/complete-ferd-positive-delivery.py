#!/usr/bin/env python3
"""Complete empty mandatory FeRD delivery containers in positive candidates.

The date is project-authored; negative cases are never rewritten. Outcomes and
full validation remain subject to the normal CI gates.
"""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
root=Path('tests/Conformance/generated')
rsm='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
udt='{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}'
for profile in ('zugferd-basic','zugferd-comfort','zugferd-extended'):
 folder=root/profile
 for manifest_path in [folder/'manifest.json',*folder.glob('*/manifest.json')]:
  manifest=json.loads(manifest_path.read_text());cases=manifest.get('cases',[]);changed=False
  negatives={c['path'] for c in cases if c.get('expectedRuleOutcome')=='error' or c.get('expectedValid') is False}
  for case in cases:
   if case['path'] in negatives or not (case.get('expectedRuleOutcome')=='success' or case.get('expectedValid') is True):continue
   path=manifest_path.parent/case['path'];doc=ET.parse(path).getroot()
   delivery=doc.find(rsm+'SupplyChainTradeTransaction/'+ram+'ApplicableHeaderTradeDelivery')
   if delivery is None or len(delivery) or (delivery.text or '').strip():continue
   event=ET.SubElement(delivery,ram+'ActualDeliverySupplyChainEvent');date=ET.SubElement(event,ram+'OccurrenceDateTime');ET.SubElement(date,udt+'DateTimeString',{'format':'102'}).text='20261201'
   data=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(data);digest=hashlib.sha256(data).hexdigest()
   for same in cases:
    if same.get('path')==case['path']:
     key='xmlSha256' if 'xmlSha256' in same else 'sha256'
     if key in same:same[key]=digest
   changed=True
  if changed:manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
