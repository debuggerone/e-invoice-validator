#!/usr/bin/env python3
"""Retain the FC target and add the independent required VA registration."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';folder=Path('tests/Conformance/generated/zugferd-basic-wl')
for manifest_path in folder.glob('*/manifest.json'):
 data=json.loads(manifest_path.read_text());modified=False
 for case in data['cases']:
  if case.get('expectedRule') not in ('FX-SCH-A-000037','FX-SCH-A-000411') or case.get('expectedRuleOutcome')!='success':continue
  path=manifest_path.parent/case['path'];raw=path.read_bytes()
  if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch')
  doc=ET.fromstring(raw);seller=doc.find('.//'+ram+'SellerTradeParty')
  if seller is None or any(x.get('schemeID')=='VA' for x in seller.findall(ram+'SpecifiedTaxRegistration/'+ram+'ID')):continue
  registration=ET.SubElement(seller,ram+'SpecifiedTaxRegistration');ET.SubElement(registration,ram+'ID',{'schemeID':'VA'}).text='DE123456789'
  raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(raw);case['sha256']=hashlib.sha256(raw).hexdigest();modified=True
 if modified:manifest_path.write_text(json.dumps(data,indent=2)+'\n')
