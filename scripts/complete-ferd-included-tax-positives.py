#!/usr/bin/env python3
"""Complete the original EXTENDED included-tax contexts in positive witnesses."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
ids={'FX-SCH-A-'+str(n).zfill(6) for n in range(1060,1067)} | {'FX-SCH-A-000956'}
for folder in (Path('tests/Conformance/generated/zugferd-extended/rule-structure'),Path('tests/Conformance/generated/zugferd-extended/codelist-static')):
 manifest_path=folder/'manifest.json';manifest=json.loads(manifest_path.read_text())
 for case in manifest['cases']:
  if case.get('expectedRule') not in ids or case.get('expectedRuleOutcome')!='success':continue
  path=folder/case['path'];doc=ET.parse(path).getroot();modified=False
  for tax in doc.iter(ram+'IncludedTradeTax'):
   sequence=['CalculatedAmount','TypeCode','ExemptionReason','BasisAmount','LineTotalBasisAmount','AllowanceChargeBasisAmount','CategoryCode','ExemptionReasonCode','TaxPointDate','DueDateTypeCode','ApplicableTradeTax','RateApplicablePercent']
   for name,value in [('CalculatedAmount','0.00'),('TypeCode','VAT'),('CategoryCode','S'),('RateApplicablePercent','19')]:
    node=tax.find(ram+name)
    if node is None:
     node=ET.Element(ram+name);index=next((i for i,n in enumerate(tax) if n.tag.startswith(ram) and n.tag[len(ram):] in sequence and sequence.index(n.tag[len(ram):])>sequence.index(name)),len(tax));tax.insert(index,node);modified=True
    if not (node.text or '').strip():node.text=value;modified=True
   children=list(tax)
   if all(n.tag.startswith(ram) and n.tag[len(ram):] in sequence for n in children) and children!=sorted(children,key=lambda n:sequence.index(n.tag[len(ram):])):
    tax[:]=sorted(children,key=lambda n:sequence.index(n.tag[len(ram):]));modified=True
  if modified:
   data=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(data);case['sha256']=hashlib.sha256(data).hexdigest()
 manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
