#!/usr/bin/env python3
"""Repair selected XRechnung negative XML ordering from pinned UBL/CII XSD.

This changes only explicitly named negative fixtures; it does not execute a
validator or assert that the repaired rule is reached. Source rule hashes and
positive cases remain unchanged.
"""
import hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
xs='{http://www.w3.org/2001/XMLSchema}';a='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';u='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}';b='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';r='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
release=Path('var/kosit-witness-source/config/resources');cii=release/'cii/16b/xsd/CrossIndustryInvoice_ReusableAggregateBusinessInformationEntity_100pD16B.xsd';ubl=release/'ubl/2.1/xsd/common/UBL-CommonAggregateComponents-2.1.xsd';orders={}
for path,digest in ((cii,'1c42244298a863bcc0b5196983ff0a5d084fcabe58aea77ef82b242e7cd0ddfd'),(ubl,'580b5af6f68f7f556bd15945ba0e819cbf561442c81694f9b9468036ebedec4d')):
 if hashlib.sha256(path.read_bytes()).hexdigest()!=digest:raise ValueError('Schema source hash mismatch: '+str(path))
for path,prefix,mapping in ((cii,a,{'ApplicableHeaderTradeAgreement':'HeaderTradeAgreementType','ApplicableHeaderTradeSettlement':'HeaderTradeSettlementType','SpecifiedLineTradeSettlement':'LineTradeSettlementType','SpecifiedTradeProduct':'TradeProductType','SellerTradeParty':'TradePartyType','BuyerTradeParty':'TradePartyType','AdditionalReferencedDocument':'ReferencedDocumentType','SpecifiedTradeSettlementPaymentMeans':'TradeSettlementPaymentMeansType','ApplicableProductCharacteristic':'ProductCharacteristicType','SpecifiedTradeSettlementHeaderMonetarySummation':'TradeSettlementHeaderMonetarySummationType'}),(ubl,u,{'Item':'ItemType','PaymentMeans':'PaymentMeansType','CardAccount':'CardAccountType'})):
 schema=ET.parse(path).getroot()
 for tag,name in mapping.items():
  typ=next(n for n in schema.findall(xs+'complexType') if n.get('name')==name);seq=typ.find(xs+'sequence');order=[]
  for n in seq.findall(xs+'element'):
   key=n.get('name') or n.get('ref','').split(':')[-1]
   if key:order.append(key)
  orders[prefix+tag]={name:i for i,name in enumerate(order)}
ids={'BR-CL-15','BR-CL-21','BR-CL-26','BR-CL-11','BR-DE-23-b','BR-DE-24-b','BR-DE-25-b','BR-DE-TMP-32','BR-TMP-2','PEPPOL-EN16931-R005','PEPPOL-EN16931-R008','PEPPOL-EN16931-R040','PEPPOL-EN16931-R041','PEPPOL-EN16931-R042','PEPPOL-EN16931-R043-1','PEPPOL-EN16931-R054','PEPPOL-EN16931-R055','PEPPOL-EN16931-R110','PEPPOL-EN16931-R111','BR-DE-CVD-04','BR-DE-CVD-05'}
for profile in ('xrechnung-ubl-invoice','xrechnung-ubl-creditnote','xrechnung-cii'):
 root=Path('tests/Conformance/generated')/profile/'rule-kosit';manifest=root/'manifest.json';data=json.loads(manifest.read_text())
 for case in data['cases']:
  rid=case['expectedRule']
  if case['expectedRuleOutcome']!='error' or not (rid in ids or rid.startswith('BR-DEX-')):continue
  path=root/case['path'];tree=ET.fromstring(path.read_bytes());changed=False
  if rid=='BR-DE-TMP-32' and not profile.endswith('cii'):
   for line in list(tree.findall('./'+u+'InvoiceLine'))+list(tree.findall('./'+u+'CreditNoteLine')):
    for period in line.findall('./'+u+'InvoicePeriod'):line.remove(period);changed=True
  for card in tree.iter(u+'CardAccount'):
   if card.find(b+'PrimaryAccountNumberID') is not None and card.find(b+'NetworkID') is None:ET.SubElement(card,b+'NetworkID').text='VISA';changed=True
  if rid=='PEPPOL-EN16931-R008' and not profile.endswith('cii'):
   for note in tree.findall('./'+b+'Note'):
    if not (note.text or '').strip():
     tree.remove(note);currency=tree.find('./'+b+'DocumentCurrencyCode');tree.insert(list(tree).index(currency),note);changed=True
  for parent in tree.iter():
   order=orders.get(parent.tag)
   if order:
    children=list(parent);sorted_children=sorted(children,key=lambda n:order.get(n.tag.rsplit('}',1)[-1],len(order)))
    if children!=sorted_children:parent[:]=sorted_children;changed=True
  if changed:
   payload=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';path.write_bytes(payload);case['sha256']=hashlib.sha256(payload).hexdigest();case['qualification']='Rule-targeted negative candidate reordered using pinned UBL/CII XSD; source predicate, actual schema outcome and rule diagnostic remain unverified pending #81.'
 manifest.write_text(json.dumps(data,indent=2)+'\n')
