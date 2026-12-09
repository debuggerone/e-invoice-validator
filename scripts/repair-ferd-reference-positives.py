#!/usr/bin/env python3
"""Repair independently observed FeRD reference, currency and MIME contexts."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
references={'FX-SCH-A-'+x for x in ('000282','000465','000596','000637','000638','000639','000641','000642','000645','000646','000705','000706','000707','000731','000732','000784','000785','000790','000791','000792','000793','000863','000617')}
others={'FX-SCH-A-000332','FX-SCH-A-000333'}
for profile in ('zugferd-basic-wl','zugferd-basic','zugferd-comfort','zugferd-extended'):
 for manifest_path in (Path('tests/Conformance/generated')/profile).glob('*/manifest.json'):
  m=json.loads(manifest_path.read_text());modified=False
  for case in m.get('cases',[]):
   rid=case.get('expectedRule')
   if rid not in references|others or case.get('expectedRuleOutcome')!='success':continue
   path=manifest_path.parent/case['path'];raw=path.read_bytes()
   if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch')
   doc=ET.fromstring(raw);changed=False
   if rid in references:
    for node in doc.iter():
     if node.tag not in {ram+'AdditionalReferencedDocument',ram+'InvoiceReferencedDocument',ram+'ContractReferencedDocument',ram+'QuotationReferencedDocument',ram+'UltimateCustomerOrderReferencedDocument',ram+'DespatchAdviceReferencedDocument',ram+'ReceivingAdviceReferencedDocument'}:continue
     if node.find(ram+'IssuerAssignedID') is None:
      child=ET.Element(ram+'IssuerAssignedID');child.text='REFERENCE-1';node.insert(0,child);changed=True
     if rid in {'FX-SCH-A-000617'} and node.find(ram+'TypeCode') is None:
      typecode=ET.Element(ram+'TypeCode');typecode.text='130';node.insert(1,typecode);changed=True
     for binary in node.findall(ram+'AttachmentBinaryObject'):
      if binary.get('mimeCode')=='1':binary.set('mimeCode','application/pdf');changed=True
   if rid in {'FX-SCH-A-000332','FX-SCH-A-000333'}:
    for exchange in doc.iter(ram+'TaxApplicableTradeCurrencyExchange'):
     for name,value in [('SourceCurrencyCode','EUR'),('TargetCurrencyCode','USD')]:
      node=exchange.find(ram+name)
      if node is not None and node.text=='1':node.text=value;changed=True
   if changed:
    raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(raw);case['sha256']=hashlib.sha256(raw).hexdigest();modified=True
  if modified:manifest_path.write_text(json.dumps(m,indent=2)+'\n')
