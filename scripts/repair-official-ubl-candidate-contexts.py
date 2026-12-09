#!/usr/bin/env python3
"""Repair four EN/XRechnung UBL contexts observed in official-assets run 7."""
import hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
base=Path('tests/Conformance/generated');cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
for profile in ('en16931-ubl-invoice','en16931-ubl-creditnote','xrechnung-ubl-invoice','xrechnung-ubl-creditnote'):
 folder=base/profile/'rule-complex';p=folder/'manifest.json';manifest=json.loads(p.read_text());modified=False
 for case in manifest['cases']:
  name=case['path'];action=None
  if name=='BR-DEC-13-precision-error.xml':action='precision'
  if profile.endswith('creditnote') and name in ('BR-CO-03-active-business-success.xml','BR-CO-03-active-business-error.xml'):action='order'
  if action is None:continue
  path=folder/name;raw=path.read_bytes()
  if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch: '+str(path))
  doc=ET.fromstring(raw)
  if action=='precision':
   amount=doc.find(cac+'TaxTotal/'+cbc+'TaxAmount')
   if amount is None:raise ValueError('Missing target amount')
   amount.text='19.001';amount.set('currencyID','')
   if amount.find(cbc+'DocumentCurrencyCode') is None:ET.SubElement(amount,cbc+'DocumentCurrencyCode')
   case['expectedStage']='xsd'
   case['qualification']='The original CEN selector reads DocumentCurrencyCode relative to simple-content TaxAmount. This deliberately schema-invalid target requires the original rule diagnostic after the XSD stop.'
  else:
   date=doc.find(cbc+'TaxPointDate');anchor=doc.find(cbc+'CreditNoteTypeCode')
   if date is None or anchor is None:raise ValueError('Missing credit note date or type')
   doc.remove(date);doc.insert(list(doc).index(anchor),date)
  content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(content);case['sha256']=hashlib.sha256(content).hexdigest();modified=True
 if modified:p.write_text(json.dumps(manifest,indent=2)+'\n')
