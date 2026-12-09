#!/usr/bin/env python3
"""Generate synthetic Icelandic and Dutch Peppol witness candidates."""
import json,hashlib,copy,importlib.util,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);s='{http://purl.oclc.org/dsdl/schematron}';data=Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch').read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/PEPPOL-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned source hash mismatch')
rules={}
for node in ET.fromstring(data).iter(s+'rule'):
 for x in node.findall(s+'assert'):
  if x.get('id'):rules[x.get('id')]=(node,x)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x);plans=['IS-R-'+str(n).zfill(3) for n in range(1,11)]+['NL-R-'+str(n).zfill(3) for n in range(1,10)];path=Path('docs/validation/inventories/peppol-national-static-candidates.json');report=json.loads(path.read_text());xml_dir=Path('tests/Conformance/generated/peppol-national-rule-corpus/xml')
for group in report['profiles']:
 kind=group['kind']
 for rid in plans:
  if kind=='invoice' and rid=='NL-R-001':continue
  pos=ubl.seed(kind);supplier=pos.find(cac('AccountingSupplierParty')+'/'+cac('Party'));buyer=pos.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=pos.find(cac('PaymentMeans'));line=pos.find(cac('InvoiceLine' if kind=='invoice' else 'CreditNoteLine'));country=rid[:2]
  for party in (supplier,buyer):
   party.find(cac('PostalAddress')+'/'+cac('Country')+'/'+cbc('IdentificationCode')).text=country;legal=party.find(cac('PartyLegalEntity'));node=legal.find(cbc('CompanyID'))
   if node is None:node=ubl.add(legal,B,'CompanyID','12345678',schemeID='0196' if country=='IS' else '0106')
   node.set('schemeID','0196' if country=='IS' else '0106')
  if rid in ('IS-R-006','IS-R-007'):
   payment.find(cbc('PaymentMeansCode')).text='9' if rid.endswith('006') else '42';payment.find(cac('PayeeFinancialAccount')+'/'+cbc('ID')).text='123456789012'
  if rid in ('IS-R-008','IS-R-009','IS-R-010'):
   doc=ET.Element(cac('AdditionalDocumentReference'));ubl.add(doc,B,'ID','2026-02-20');ubl.add(doc,B,'DocumentDescription','EINDAGI');ubl.insert_before(pos,doc,cac('AccountingSupplierParty'));due=pos.find(cbc('DueDate'))
   if kind=='invoice':
    if due is None:due=ET.Element(cbc('DueDate'));ubl.insert_before(pos,due,cbc('InvoiceTypeCode'))
    due.text='2026-02-10'
   elif rid in ('IS-R-008','IS-R-009','IS-R-010'):
    pos.remove(doc)
  if country=='NL' and kind=='creditnote':
   ref=ET.Element(cac('BillingReference'));ubl.add(ubl.add(ref,C,'InvoiceDocumentReference'),B,'ID','ORIGINAL');ubl.insert_before(pos,ref,cac('AccountingSupplierParty'))
  if rid=='NL-R-006':
   rep=ET.Element(cac('TaxRepresentativeParty'));address=ubl.add(rep,C,'PostalAddress');ubl.add(address,B,'StreetName','Street');ubl.add(address,B,'CityName','City');ubl.add(address,B,'PostalZone','1234AA');ubl.add(ubl.add(address,C,'Country'),B,'IdentificationCode','NL');ubl.insert_before(pos,rep,cac('PaymentMeans'))
  if rid=='NL-R-009':
   order=ET.Element(cac('OrderReference'));ubl.add(order,B,'ID','ORDER');ubl.insert_before(pos,order,cac('BillingReference') if kind=='creditnote' else cac('AccountingSupplierParty'));ln=ET.Element(cac('OrderLineReference'));ubl.add(ln,B,'LineID','1');ubl.insert_before(line,ln,cac('Item'))
  neg=copy.deepcopy(pos);supplier=neg.find(cac('AccountingSupplierParty')+'/'+cac('Party'));buyer=neg.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=neg.find(cac('PaymentMeans'));line=neg.find(cac('InvoiceLine' if kind=='invoice' else 'CreditNoteLine'))
  if rid=='IS-R-001':neg.find(cbc('InvoiceTypeCode' if kind=='invoice' else 'CreditNoteTypeCode')).text='384'
  elif rid in ('IS-R-002','NL-R-003'):supplier.find(cac('PartyLegalEntity')+'/'+cbc('CompanyID')).set('schemeID','0088')
  elif rid in ('IS-R-004','NL-R-005'):buyer.find(cac('PartyLegalEntity')+'/'+cbc('CompanyID')).set('schemeID','0088')
  elif rid in ('IS-R-003','NL-R-002'):address=supplier.find(cac('PostalAddress'));address.remove(address.find(cbc('StreetName')))
  elif rid in ('IS-R-005','NL-R-004'):address=buyer.find(cac('PostalAddress'));address.remove(address.find(cbc('StreetName')))
  elif rid in ('IS-R-006','IS-R-007'):payment.find(cac('PayeeFinancialAccount')+'/'+cbc('ID')).text='123'
  elif rid=='IS-R-008':
   if kind=='creditnote':ubl.insert_before(neg,copy.deepcopy(doc),cac('AccountingSupplierParty'))
   neg.find(cac('AdditionalDocumentReference')+'/'+cbc('ID')).text='not-a-date'
  elif rid=='IS-R-009':
   if kind=='invoice':neg.remove(neg.find(cbc('DueDate')))
   else:ubl.insert_before(neg,copy.deepcopy(doc),cac('AccountingSupplierParty'))
  elif rid=='IS-R-010':
   if kind=='invoice':neg.find(cbc('DueDate')).text='2026-03-01'
   else:
    ubl.insert_before(neg,copy.deepcopy(doc),cac('AccountingSupplierParty'));due=ET.Element(cbc('DueDate'));due.text='2026-03-01';ubl.insert_before(neg,due,cbc('CreditNoteTypeCode'))
  elif rid=='NL-R-001':neg.remove(neg.find(cac('BillingReference')))
  elif rid=='NL-R-006':address=neg.find(cac('TaxRepresentativeParty')+'/'+cac('PostalAddress'));address.remove(address.find(cbc('StreetName')))
  elif rid=='NL-R-007':
   neg.remove(payment)
   if kind=='creditnote':neg.find(cac('LegalMonetaryTotal')+'/'+cbc('PayableAmount')).text='-1.00'
  elif rid=='NL-R-008':payment.find(cbc('PaymentMeansCode')).text='99'
  elif rid=='NL-R-009':neg.remove(neg.find(cac('OrderReference')))
  context,assertion=rules[rid];refs=[]
  for doc in (pos,neg):
   content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(content);target=xml_dir/(digest+'.xml');target.write_bytes(content);refs.append({'path':str(target),'sha256':digest})
  refs[1]['severity']='warning' if assertion.get('flag')=='warning' else 'error';row={'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'Project-authored national context candidate; schema validity, selector activation and actual diagnostics await CI (#81).'};group['rules']=[r for r in group['rules'] if r['id']!=rid];group['rules'].append(row)
  if kind=='creditnote' and rid=='IS-R-010':refs[1]['expected_stage']='rule-or-schema'
path.write_text(json.dumps(report,indent=2)+'\n')
