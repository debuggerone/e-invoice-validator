#!/usr/bin/env python3
"""Repair the named official-assets replay failures without running validation.

The observed rule outcome remains unverified. Only the listed positive cases,
wrong-syntax code-list cases and scenario severity metadata are touched.
"""
import hashlib,json,sys,xml.etree.ElementTree as ET
from pathlib import Path
sys.path.insert(0,str(Path('scripts').resolve()))
from xrechnung_fixture_context import SchemaOrder,complete
release=Path('var/kosit-witness-source/config/resources')
for path,digest in ((release/'cii/16b/xsd/CrossIndustryInvoice_ReusableAggregateBusinessInformationEntity_100pD16B.xsd','1c42244298a863bcc0b5196983ff0a5d084fcabe58aea77ef82b242e7cd0ddfd'),(release/'ubl/2.1/xsd/common/UBL-CommonAggregateComponents-2.1.xsd','580b5af6f68f7f556bd15945ba0e819cbf561442c81694f9b9468036ebedec4d')):
 if hashlib.sha256(path.read_bytes()).hexdigest()!=digest:raise ValueError('Schema source hash mismatch: '+str(path))
schema=SchemaOrder(release);scenarios=json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios'];basic='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0';cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
ids={'BR-DE-CVD-02','BR-DE-CVD-03','BR-DE-CVD-04','BR-DE-CVD-05','BR-DE-CVD-06-a','BR-DE-CVD-06-b','BR-DE-24-a','BR-DE-24-b','BR-CL-01','BR-CL-15','BR-CL-21','BR-DEX-04','BR-DEX-05','BR-DEX-06','BR-DEX-07','PEPPOL-EN16931-R005','PEPPOL-EN16931-R008','PEPPOL-EN16931-R020','PEPPOL-EN16931-R040','PEPPOL-EN16931-R041','PEPPOL-EN16931-R042','PEPPOL-EN16931-R043-1','PEPPOL-EN16931-R054','PEPPOL-EN16931-R055','PEPPOL-EN16931-R110','PEPPOL-EN16931-R111','BR-TMP-2'}
def reorder(node,typ=None):
 typ=typ or schema.global_types.get(node.tag);fields=schema.types.get(typ)
 if not fields:return
 order={tag:i for i,tag in enumerate(fields)};children=list(node);node[:]=sorted(children,key=lambda x:order.get(x.tag,len(order)))
 for child in node:reorder(child,fields.get(child.tag) or schema.global_types.get(child.tag))
for profile in ('xrechnung-ubl-invoice','xrechnung-ubl-creditnote','xrechnung-cii'):
 root=Path('tests/Conformance/generated')/profile/'rule-kosit';manifest=root/'manifest.json';data=json.loads(manifest.read_text());syntax='cii' if profile.endswith('cii') else 'ubl-creditnote' if profile.endswith('creditnote') else 'ubl-invoice'
 for case in data['cases']:
  identity=case.get('expectedSpecificationId',basic);scenario=next((x for x in scenarios if x['syntax']==syntax and identity in x['document_identifiers']),None)
  if scenario is None:continue
  overrides={x['rule_id']:x['level'] for x in scenario['severity_overrides']}
  rid=case['expectedRule'];outcome=case['expectedRuleOutcome'];name=case['path'];wrong_kind=syntax=='ubl-invoice' and '-codes-UNCL1001-cn-' in name
  if outcome=='error' and rid in overrides:case['expectedSeverity']='error' if overrides[rid]=='fatal' else overrides[rid]
  if not (outcome=='success' and rid in ids or wrong_kind):continue
  path=root/name;tree=ET.fromstring(path.read_bytes())
  if wrong_kind:
   tree.tag='{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice'
   for node in tree.iter():
    if node.tag==cac+'CreditNoteLine':node.tag=cac+'InvoiceLine'
    elif node.tag==cbc+'CreditedQuantity':node.tag=cbc+'InvoicedQuantity'
    elif node.tag==cbc+'CreditNoteTypeCode':node.tag=cbc+'InvoiceTypeCode';node.text='380' if node.text=='381' else node.text
  for card in tree.iter(cac+'CardAccount'):
   if card.find(cbc+'PrimaryAccountNumberID') is not None and card.find(cbc+'NetworkID') is None:ET.SubElement(card,cbc+'NetworkID').text='VISA'
  reorder(tree)
  payload=ET.tostring(tree,encoding='utf-8',xml_declaration=True)
  if outcome=='success':payload=complete(schema,payload,'#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_' in identity)
  tree=ET.fromstring(payload)
  if rid=='BR-CL-15' and syntax.startswith('ubl-'):
   for item in tree.iter(cac+'Item'):
    for duplicate in item.findall(cac+'OriginCountry')[1:]:item.remove(duplicate)
  reorder(tree);payload=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';path.write_bytes(payload);case['sha256']=hashlib.sha256(payload).hexdigest();case['qualification']='Rule-targeted candidate corrected using pinned schema order and completed positive context; actual schema and rule outcome await CI (#81).'
 manifest.write_text(json.dumps(data,indent=2)+'\n')
