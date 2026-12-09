#!/usr/bin/env python3
"""Repair the project-authored BASIC WL seed and derived fixture baselines.

An absent tax node on a negative fixture is preserved if any paired positive
for the same rule has one: its removal can be the asserted mutation. No
validator or test is run; all expectations remain subject to CI replay.
"""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET

root=Path('tests/Conformance/generated/zugferd-basic-wl')
rsm='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
def settlement(doc):
 return doc.find(rsm+'SupplyChainTradeTransaction/'+ram+'ApplicableHeaderTradeSettlement')
def has_tax(path):
 s=settlement(ET.parse(path).getroot());return s is not None and s.find(ram+'ApplicableTradeTax') is not None
def repair(path):
 doc=ET.parse(path).getroot();s=settlement(doc)
 if s is None or s.find(ram+'ApplicableTradeTax') is not None:return False
 tax=ET.Element(ram+'ApplicableTradeTax')
 for name,value in [('CalculatedAmount','19.00'),('TypeCode','VAT'),('BasisAmount','100.00'),('CategoryCode','S'),('RateApplicablePercent','19')]:ET.SubElement(tax,ram+name).text=value
 later={'BillingSpecifiedPeriod','SpecifiedTradeAllowanceCharge','SpecifiedTradePaymentTerms','SpecifiedTradeSettlementHeaderMonetarySummation','InvoiceReferencedDocument','ReceivableSpecifiedTradeAccountingAccount'}
 index=next((i for i,n in enumerate(s) if n.tag.rsplit('}',1)[-1] in later),len(s));s.insert(index,tax)
 path.write_bytes(ET.tostring(doc,encoding='utf-8',xml_declaration=True));return True

def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest()
seed=root/'positive.xml';previous=digest(seed);repair(seed);current=digest(seed)
for manifest_path in [root/'manifest.json',*root.glob('*/manifest.json')]:
 manifest=json.loads(manifest_path.read_text());cases=manifest.get('cases',[]);folder=manifest_path.parent
 positives={}
 for case in cases:
  if case.get('expectedRuleOutcome')=='success':
   path=folder/case['path'];positives.setdefault(case.get('expectedRule'),[]).append(has_tax(path))
 for case in cases:
  path=folder/case['path'];outcome=case.get('expectedRuleOutcome')
  preserve=outcome=='error' and not has_tax(path) and any(positives.get(case.get('expectedRule'),[]))
  if not preserve:repair(path)
  key='xmlSha256' if 'xmlSha256' in case else 'sha256'
  if key in case:case[key]=digest(path)
  if case.get('seedSha256')==previous:case['seedSha256']=current
 manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
