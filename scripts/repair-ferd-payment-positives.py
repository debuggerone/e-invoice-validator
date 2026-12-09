#!/usr/bin/env python3
"""Repair payment-code context around observed positive FeRD assertions."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';rules={'BR-51','FX-SCH-A-000195','FX-SCH-A-000608','FX-SCH-A-001008'}
for profile in ('zugferd-basic-wl','zugferd-basic','zugferd-comfort','zugferd-extended'):
 for manifest_path in (Path('tests/Conformance/generated')/profile).glob('*/manifest.json'):
  m=json.loads(manifest_path.read_text());modified=False
  for case in m.get('cases',[]):
   if case.get('expectedRule') not in rules or case.get('expectedRuleOutcome')!='success':continue
   path=manifest_path.parent/case['path'];raw=path.read_bytes()
   if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch')
   doc=ET.fromstring(raw);changed=False
   for means in doc.iter(ram+'SpecifiedTradeSettlementPaymentMeans'):
    code=means.find(ram+'TypeCode')
    if code is not None and (code.text or '').strip()=='380':code.text='30';changed=True
    if case.get('expectedRule')=='FX-SCH-A-000195' and code is not None and code.text in ('30','58') and means.find(ram+'PayeePartyCreditorFinancialAccount') is None:
     account=ET.SubElement(means,ram+'PayeePartyCreditorFinancialAccount');ET.SubElement(account,ram+'IBANID').text='DE89370400440532013000';changed=True
   if changed:
    raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(raw);case['sha256']=hashlib.sha256(raw).hexdigest();modified=True
  if modified:manifest_path.write_text(json.dumps(m,indent=2)+'\n')
