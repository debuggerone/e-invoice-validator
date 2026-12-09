#!/usr/bin/env python3
"""Complete arithmetic of four IGIC allowance/charge positive witnesses."""
import hashlib,json
from decimal import Decimal,ROUND_HALF_UP
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';profiles=('zugferd-basic-wl','zugferd-basic','zugferd-comfort','zugferd-extended');rules={'BR-AF-03','BR-AF-04','BR-AF-06','BR-AF-07'}
for profile in profiles:
 for manifest_path in (Path('tests/Conformance/generated')/profile).glob('*/manifest.json'):
  data=json.loads(manifest_path.read_text());modified=False
  for case in data.get('cases',[]):
   if case.get('expectedRule') not in rules or case.get('expectedRuleOutcome')!='success':continue
   path=manifest_path.parent/case['path'];raw=path.read_bytes()
   if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch')
   doc=ET.fromstring(raw);settle=doc.find('.//'+ram+'ApplicableHeaderTradeSettlement');tax=settle.find(ram+'ApplicableTradeTax');summary=settle.find(ram+'SpecifiedTradeSettlementHeaderMonetarySummation')
   if tax is None or summary is None or tax.findtext(ram+'CategoryCode')!='L':continue
   taxable=Decimal(tax.findtext(ram+'BasisAmount'));rate=Decimal(tax.findtext(ram+'RateApplicablePercent'));amount=(taxable*rate/100).quantize(Decimal('.01'),rounding=ROUND_HALF_UP)
   tax.find(ram+'CalculatedAmount').text=f'{amount:.2f}';summary.find(ram+'TaxTotalAmount').text=f'{amount:.2f}'
   for field in ('GrandTotalAmount','DuePayableAmount'):summary.find(ram+field).text=f'{taxable+amount:.2f}'
   raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(raw);case['sha256']=hashlib.sha256(raw).hexdigest();modified=True
  if modified:manifest_path.write_text(json.dumps(data,indent=2)+'\n')
