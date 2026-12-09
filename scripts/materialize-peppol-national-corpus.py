#!/usr/bin/env python3
"""Materialize synthetic Peppol and German-profile business-rule candidates.

Each named mutation activates a source rule context in a complete project-authored
UBL document. No validator, test or compiled stylesheet is executed here.
"""
import collections,copy,hashlib,importlib.util,json
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();S='{http://purl.oclc.org/dsdl/schematron}'
spec=importlib.util.spec_from_file_location('ubl_seed',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x)
source_path=Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch');data=source_path.read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/PEPPOL-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned Peppol source SHA mismatch')
rules={}
for node in ET.fromstring(data).iter(S+'rule'):
 for a in node.findall(S+'assert'):
  if a.get('id'):rules[a.get('id')]={'id':a.get('id'),'flag':a.get('flag'),'context_hash':sha((node.get('context') or '').encode()),'predicate_hash':sha((a.get('test') or '').encode())}
plans=['PEPPOL-EN16931-R002','PEPPOL-EN16931-R003','PEPPOL-EN16931-R005','PEPPOL-EN16931-R010','PEPPOL-EN16931-R020','PEPPOL-EN16931-R051','PEPPOL-EN16931-R053','PEPPOL-EN16931-R054','PEPPOL-EN16931-R120','PEPPOL-EN16931-R121','PEPPOL-EN16931-P0100','PEPPOL-EN16931-P0101','PEPPOL-EN16931-P0104','PEPPOL-EN16931-P0105','PEPPOL-EN16931-P0106','PEPPOL-EN16931-P0107','PEPPOL-EN16931-P0108','PEPPOL-EN16931-P0109','PEPPOL-EN16931-P0110','PEPPOL-EN16931-P0111','PEPPOL-EN16931-CL001','PEPPOL-EN16931-CL002','PEPPOL-EN16931-CL003','PEPPOL-EN16931-CL006','PEPPOL-EN16931-CL007','PEPPOL-EN16931-CL008','DE-R-001','DE-R-002','DE-R-003','DE-R-004','DE-R-005','DE-R-006','DE-R-007','DE-R-008','DE-R-009','DE-R-014','DE-R-015','DE-R-019','DE-R-020','DE-R-023-1','DE-R-023-2','DE-R-024-1','DE-R-024-2','DE-R-025-1','DE-R-025-2','DE-R-027','DE-R-028','DE-R-010','DE-R-011','DE-R-016','DE-R-017','DE-R-018','DE-R-022','DE-R-026','DE-R-030','DE-R-031','DE-R-T02','PEPPOL-EN16931-P0112','PEPPOL-EN16931-R040','PEPPOL-EN16931-R043','PEPPOL-EN16931-R044','PEPPOL-EN16931-R046','PEPPOL-EN16931-R055','PEPPOL-EN16931-R061','PEPPOL-EN16931-R080','PEPPOL-EN16931-R100','PEPPOL-EN16931-R101','PEPPOL-EN16931-R110','PEPPOL-EN16931-R111','PEPPOL-EN16931-R130']
exempt={'P0104':('VATEX-EU-G','G'),'P0105':('VATEX-EU-O','O'),'P0106':('VATEX-EU-IC','K'),'P0107':('VATEX-EU-AE','AE'),'P0108':('VATEX-EU-D','E'),'P0109':('VATEX-EU-F','E'),'P0110':('VATEX-EU-I','E'),'P0111':('VATEX-EU-J','E')}

def remove(parent,child):
 if child is None:raise ValueError('required candidate component missing')
 parent.remove(child)

def prepare(doc,rid,kind):
 supplier=doc.find(cac('AccountingSupplierParty')+'/'+cac('Party'));customer=doc.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=doc.find(cac('PaymentMeans'));line=doc.find(cac('InvoiceLine' if kind=='invoice' else 'CreditNoteLine'))
 contact=None
 if rid in ('DE-R-002','DE-R-005','DE-R-006','DE-R-007','DE-R-027','DE-R-028'):
  contact=ubl.add(supplier,C,'Contact');ubl.add(contact,B,'Name','Example contact');ubl.add(contact,B,'Telephone','+49 30 1234567');ubl.add(contact,B,'ElectronicMail','contact@example.invalid')
 if rid=='PEPPOL-EN16931-R002':
  # The source allows two notes for DE-to-DE transactions; activate the other branch.
  for party in (supplier,customer):
   party.find(cac('PostalAddress')+'/'+cac('Country')+'/'+cbc('IdentificationCode')).text='GB'
   party.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='GB123456789'
  note=ET.Element(cbc('Note'));note.text='Synthetic note';ubl.insert_before(doc,note,cbc('DocumentCurrencyCode'))
 if rid=='PEPPOL-EN16931-R005':
  code=ET.Element(cbc('TaxCurrencyCode'));code.text='USD';ubl.insert_before(doc,code,cbc('BuyerReference'))
  total=ET.Element(cac('TaxTotal'));ubl.add(total,B,'TaxAmount','20.00',currencyID='USD');ubl.insert_before(doc,total,cac('LegalMonetaryTotal'))
 if rid=='PEPPOL-EN16931-R121':ubl.add(line.find(cac('Price')),B,'BaseQuantity','1',unitCode='C62')
 if rid in ('DE-R-019','DE-R-020','DE-R-024-1','DE-R-024-2','DE-R-025-1','DE-R-025-2'):
  code={'DE-R-019':'58','DE-R-020':'59','DE-R-024-1':'48','DE-R-024-2':'48','DE-R-025-1':'59','DE-R-025-2':'59'}[rid];payment.find(cbc('PaymentMeansCode')).text=code
  if code in ('48','59'):remove(payment,payment.find(cac('PayeeFinancialAccount')))
  if code=='48':
   card=ubl.add(payment,C,'CardAccount');ubl.add(card,B,'PrimaryAccountNumberID','1234');ubl.add(card,B,'NetworkID','VISA')
  if code=='59':
   mandate=ubl.add(payment,C,'PaymentMandate');ubl.add(mandate,B,'ID','MANDATE-1');account=ubl.add(mandate,C,'PayerFinancialAccount');ubl.add(account,B,'ID','DE89370400440532013000')
 if rid.split('-')[-1] in exempt:
  code,category=exempt[rid.split('-')[-1]];subtotal=doc.find(cac('TaxTotal')+'/'+cac('TaxSubtotal'));taxcat=subtotal.find(cac('TaxCategory'));taxcat.find(cbc('ID')).text=category;taxcat.find(cbc('Percent')).text='0';node=ET.Element(cbc('TaxExemptionReasonCode'));node.text=code;ubl.insert_before(taxcat,node,cac('TaxScheme'));subtotal.find(cbc('TaxAmount')).text='0.00';doc.find(cac('TaxTotal')+'/'+cbc('TaxAmount')).text='0.00';total=doc.find(cac('LegalMonetaryTotal'));total.find(cbc('TaxInclusiveAmount')).text='100.00';total.find(cbc('PayableAmount')).text='100.00';linecat=line.find(cac('Item')+'/'+cac('ClassifiedTaxCategory'));linecat.find(cbc('ID')).text=category;linecat.find(cbc('Percent')).text='0'
 if rid in ('DE-R-010','DE-R-011'):
  delivery=ET.Element(cac('Delivery'));location=ubl.add(delivery,C,'DeliveryLocation');address=ubl.add(location,C,'Address');ubl.add(address,B,'CityName','Berlin');ubl.add(address,B,'PostalZone','10115');country=ubl.add(address,C,'Country');ubl.add(country,B,'IdentificationCode','DE');ubl.insert_before(doc,delivery,cac('PaymentMeans'))
 if rid=='DE-R-018':
  terms=ET.Element(cac('PaymentTerms'));ubl.add(terms,B,'Note','#SKONTO#TAGE=10#PROZENT=2.00#\n');ubl.insert_before(doc,terms,cac('TaxTotal'))
 if rid=='DE-R-022':
  for number in (1,2):
   ref=ET.Element(cac('AdditionalDocumentReference'));ubl.add(ref,B,'ID','DOC-'+str(number));att=ubl.add(ref,C,'Attachment');ubl.add(att,B,'EmbeddedDocumentBinaryObject','U3ludGhldGlj',mimeCode='application/pdf',filename='document-'+str(number)+'.pdf');ubl.insert_before(doc,ref,cac('AccountingSupplierParty'))
 if rid=='DE-R-026':
  doc.find(cbc('InvoiceTypeCode' if kind=='invoice' else 'CreditNoteTypeCode')).text='384';ref=ET.Element(cac('BillingReference'));original=ubl.add(ref,C,'InvoiceDocumentReference');ubl.add(original,B,'ID','ORIGINAL-1');ubl.insert_before(doc,ref,cac('AccountingSupplierParty'))
 if rid in ('DE-R-030','DE-R-031','PEPPOL-EN16931-R061'):
  prepare(doc,'DE-R-025-1',kind)
  if rid=='DE-R-030':ident=ET.Element(cac('PartyIdentification'));ubl.add(ident,B,'ID','SYNTHETIC-CREDITOR',schemeID='SEPA');ubl.insert_before(supplier,ident,cac('PartyName'))
 if rid=='DE-R-T02':
  ref=ET.Element(cac('AdditionalDocumentReference'));ubl.add(ref,B,'ID','DOC-1');att=ubl.add(ref,C,'Attachment');external=ubl.add(att,C,'ExternalReference');ubl.add(external,B,'URI','https://example.invalid/invoice');ubl.insert_before(doc,ref,cac('AccountingSupplierParty'))
 if rid=='PEPPOL-EN16931-P0112':
  for party in (supplier,customer):
   party.find(cac('PostalAddress')+'/'+cac('Country')+'/'+cbc('IdentificationCode')).text='GB';party.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='GB123456789'
 if rid in ('PEPPOL-EN16931-R040','PEPPOL-EN16931-R043'):
  node,_=ubl.target(doc,kind,'allowance');allowance=doc.find(cac('AllowanceCharge'));node.text='95'
  if rid.endswith('R040'):
   multiplier=ET.Element(cbc('MultiplierFactorNumeric'));multiplier.text='10';ubl.insert_before(allowance,multiplier,cbc('Amount'));allowance.find(cbc('Amount')).text='10.00';amount=ET.Element(cbc('BaseAmount'),{'currencyID':'EUR'});amount.text='100.00';ubl.insert_before(allowance,amount,cac('TaxCategory'))
 if rid in ('PEPPOL-EN16931-R044','PEPPOL-EN16931-R046'):
  price=line.find(cac('Price'));allowance=ubl.add(price,C,'AllowanceCharge');ubl.add(allowance,B,'ChargeIndicator','false');ubl.add(allowance,B,'Amount','10.00',currencyID='EUR')
  if rid.endswith('R046'):ubl.add(allowance,B,'BaseAmount','110.00',currencyID='EUR')
 if rid=='PEPPOL-EN16931-R055':prepare(doc,'PEPPOL-EN16931-R005',kind)
 if rid=='PEPPOL-EN16931-R080':
  ref=ET.Element(cac('AdditionalDocumentReference'));ubl.add(ref,B,'ID','SUPPORT-1');ubl.add(ref,B,'DocumentTypeCode','50');ubl.insert_before(doc,ref,cac('AccountingSupplierParty'))
 if rid in ('PEPPOL-EN16931-R100','PEPPOL-EN16931-R101'):
  ref=ET.Element(cac('DocumentReference'));ubl.add(ref,B,'ID','LINE-REF-1');ubl.add(ref,B,'DocumentTypeCode','130');ubl.insert_before(line,ref,cac('Item'))
 if rid in ('PEPPOL-EN16931-R110','PEPPOL-EN16931-R111'):
  period=ET.Element(cac('InvoicePeriod'));ubl.add(period,B,'StartDate','2026-01-10');ubl.add(period,B,'EndDate','2026-01-20');ubl.insert_before(line,period,cac('Item'))
 if rid=='PEPPOL-EN16931-R130':ubl.add(line.find(cac('Price')),B,'BaseQuantity','1',unitCode='C62')
 if rid in ('PEPPOL-EN16931-CL001','PEPPOL-EN16931-CL002','PEPPOL-EN16931-CL003','PEPPOL-EN16931-CL006','PEPPOL-EN16931-CL008'):
  field,valid={'PEPPOL-EN16931-CL001':('mime','application/pdf'),'PEPPOL-EN16931-CL002':('allowance','95'),'PEPPOL-EN16931-CL003':('charge','AA'),'PEPPOL-EN16931-CL006':('period','3'),'PEPPOL-EN16931-CL008':('endpoint','0088')}[rid];node,attr=ubl.target(doc,kind,field)
  if attr:node.set(attr,valid)
  else:node.text=valid

def negative(doc,rid,kind):
 supplier=doc.find(cac('AccountingSupplierParty')+'/'+cac('Party'));customer=doc.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=doc.find(cac('PaymentMeans'));line=doc.find(cac('InvoiceLine' if kind=='invoice' else 'CreditNoteLine'))
 if rid=='PEPPOL-EN16931-R002':note=ET.Element(cbc('Note'));note.text='Second synthetic note';ubl.insert_before(doc,note,cbc('DocumentCurrencyCode'))
 elif rid=='PEPPOL-EN16931-R003':remove(doc,doc.find(cbc('BuyerReference')))
 elif rid=='PEPPOL-EN16931-R005':doc.find(cbc('TaxCurrencyCode')).text='EUR'
 elif rid in ('PEPPOL-EN16931-R010','PEPPOL-EN16931-R020'):
  party=customer if rid.endswith('R010') else supplier;remove(party,party.find(cbc('EndpointID')))
 elif rid=='PEPPOL-EN16931-R051':doc.find(cac('LegalMonetaryTotal')+'/'+cbc('LineExtensionAmount')).set('currencyID','USD')
 elif rid=='PEPPOL-EN16931-R053':node=copy.deepcopy(doc.find(cac('TaxTotal')));ubl.insert_before(doc,node,cac('LegalMonetaryTotal'))
 elif rid=='PEPPOL-EN16931-R054':node=ET.Element(cac('TaxTotal'));ubl.add(node,B,'TaxAmount','0.00',currencyID='EUR');ubl.insert_before(doc,node,cac('LegalMonetaryTotal'))
 elif rid=='PEPPOL-EN16931-R120':line.find(cbc('LineExtensionAmount')).text='101.00'
 elif rid=='PEPPOL-EN16931-R121':line.find(cac('Price')+'/'+cbc('BaseQuantity')).text='0'
 elif rid=='PEPPOL-EN16931-P0100':doc.find(cbc('InvoiceTypeCode')).text='381'
 elif rid=='PEPPOL-EN16931-P0101':doc.find(cbc('CreditNoteTypeCode')).text='380'
 elif rid.split('-')[-1] in exempt:doc.find(cac('TaxTotal')+'/'+cac('TaxSubtotal')+'/'+cac('TaxCategory')+'/'+cbc('ID')).text='S'
 elif rid=='DE-R-001':remove(doc,payment)
 elif rid=='DE-R-002':remove(supplier,supplier.find(cac('Contact')))
 elif rid in ('DE-R-003','DE-R-004','DE-R-008','DE-R-009'):
  party=supplier if rid in ('DE-R-003','DE-R-004') else customer;address=party.find(cac('PostalAddress'));tag='CityName' if rid in ('DE-R-003','DE-R-008') else 'PostalZone';remove(address,address.find(cbc(tag)))
 elif rid in ('DE-R-005','DE-R-006','DE-R-007'):
  contact=supplier.find(cac('Contact'));tag={'DE-R-005':'Name','DE-R-006':'Telephone','DE-R-007':'ElectronicMail'}[rid];remove(contact,contact.find(cbc(tag)))
 elif rid=='DE-R-014':cat=doc.find(cac('TaxTotal')+'/'+cac('TaxSubtotal')+'/'+cac('TaxCategory'));remove(cat,cat.find(cbc('Percent')))
 elif rid=='DE-R-015':remove(doc,doc.find(cbc('BuyerReference')))
 elif rid=='DE-R-019':payment.find(cac('PayeeFinancialAccount')+'/'+cbc('ID')).text='DE89370400440532013001'
 elif rid=='DE-R-020':payment.find(cac('PaymentMandate')+'/'+cac('PayerFinancialAccount')+'/'+cbc('ID')).text='DE89370400440532013001'
 elif rid=='DE-R-023-1':remove(payment,payment.find(cac('PayeeFinancialAccount')))
 elif rid in ('DE-R-023-2','DE-R-025-2'):
  card=ET.Element(cac('CardAccount'));ubl.add(card,B,'PrimaryAccountNumberID','1234');ubl.add(card,B,'NetworkID','VISA');ubl.insert_before(payment,card,cac('PayeeFinancialAccount') if rid=='DE-R-023-2' else cac('PaymentMandate'))
 elif rid=='DE-R-024-1':remove(payment,payment.find(cac('CardAccount')))
 elif rid=='DE-R-024-2':account=ubl.add(payment,C,'PayeeFinancialAccount');ubl.add(account,B,'ID','DE89370400440532013000')
 elif rid=='DE-R-025-1':remove(payment,payment.find(cac('PaymentMandate')))
 elif rid=='DE-R-027':supplier.find(cac('Contact')+'/'+cbc('Telephone')).text='---'
 elif rid=='DE-R-028':supplier.find(cac('Contact')+'/'+cbc('ElectronicMail')).text='not-an-email'
 elif rid in ('DE-R-010','DE-R-011'):
  address=doc.find(cac('Delivery')+'/'+cac('DeliveryLocation')+'/'+cac('Address'));tag='CityName' if rid.endswith('010') else 'PostalZone';remove(address,address.find(cbc(tag)))
 elif rid=='DE-R-016':tax=supplier.find(cac('PartyTaxScheme'));remove(tax,tax.find(cbc('CompanyID')))
 elif rid=='DE-R-017':doc.find(cbc('InvoiceTypeCode' if kind=='invoice' else 'CreditNoteTypeCode')).text='393' if kind=='invoice' else '396'
 elif rid=='DE-R-018':doc.find(cac('PaymentTerms')+'/'+cbc('Note')).text='#WRONG#\n'
 elif rid=='DE-R-022':doc.findall(cac('AdditionalDocumentReference'))[1].find(cac('Attachment')+'/'+cbc('EmbeddedDocumentBinaryObject')).set('filename','document-1.pdf')
 elif rid=='DE-R-026':remove(doc,doc.find(cac('BillingReference')))
 elif rid=='DE-R-030':
  for ident in supplier.findall(cac('PartyIdentification')):
   if ident.find(cbc('ID')).get('schemeID')=='SEPA':remove(supplier,ident);break
 elif rid=='DE-R-031':mandate=payment.find(cac('PaymentMandate'));remove(mandate,mandate.find(cac('PayerFinancialAccount')))
 elif rid=='DE-R-T02':doc.find('.//'+cac('ExternalReference')+'/'+cbc('URI')).text='not-a-uri'
 elif rid=='PEPPOL-EN16931-P0112':doc.find(cbc('InvoiceTypeCode')).text='384'
 elif rid=='PEPPOL-EN16931-R040':doc.find(cac('AllowanceCharge')+'/'+cbc('Amount')).text='20.00'
 elif rid=='PEPPOL-EN16931-R043':doc.find(cac('AllowanceCharge')+'/'+cbc('ChargeIndicator')).text='1'
 elif rid=='PEPPOL-EN16931-R044':line.find(cac('Price')+'/'+cac('AllowanceCharge')+'/'+cbc('ChargeIndicator')).text='true'
 elif rid=='PEPPOL-EN16931-R046':line.find(cac('Price')+'/'+cac('AllowanceCharge')+'/'+cbc('BaseAmount')).text='111.00'
 elif rid=='PEPPOL-EN16931-R055':doc.findall(cac('TaxTotal'))[-1].find(cbc('TaxAmount')).text='-20.00'
 elif rid=='PEPPOL-EN16931-R061':mandate=payment.find(cac('PaymentMandate'));remove(mandate,mandate.find(cbc('ID')))
 elif rid=='PEPPOL-EN16931-R080':node=copy.deepcopy(doc.find(cac('AdditionalDocumentReference')));ubl.insert_before(doc,node,cac('AccountingSupplierParty'))
 elif rid=='PEPPOL-EN16931-R100':node=copy.deepcopy(line.find(cac('DocumentReference')));ubl.insert_before(line,node,cac('Item'))
 elif rid=='PEPPOL-EN16931-R101':line.find(cac('DocumentReference')+'/'+cbc('DocumentTypeCode')).text='50'
 elif rid=='PEPPOL-EN16931-R110':line.find(cac('InvoicePeriod')+'/'+cbc('StartDate')).text='2025-12-31'
 elif rid=='PEPPOL-EN16931-R111':line.find(cac('InvoicePeriod')+'/'+cbc('EndDate')).text='2026-02-01'
 elif rid=='PEPPOL-EN16931-R130':line.find(cac('Price')+'/'+cbc('BaseQuantity')).set('unitCode','HUR')
 elif rid=='PEPPOL-EN16931-CL007':doc.find(cac('LegalMonetaryTotal')+'/'+cbc('LineExtensionAmount')).set('currencyID','ZZZ_INVALID')
 elif rid in ('PEPPOL-EN16931-CL001','PEPPOL-EN16931-CL002','PEPPOL-EN16931-CL003','PEPPOL-EN16931-CL006','PEPPOL-EN16931-CL008'):
  field={'PEPPOL-EN16931-CL001':'mime','PEPPOL-EN16931-CL002':'allowance','PEPPOL-EN16931-CL003':'charge','PEPPOL-EN16931-CL006':'period','PEPPOL-EN16931-CL008':'endpoint'}[rid]
  if field=='mime':doc.find('.//'+cbc('EmbeddedDocumentBinaryObject')).set('mimeCode','ZZZ_INVALID')
  elif field in ('allowance','charge'):doc.find(cac('AllowanceCharge')+'/'+cbc('AllowanceChargeReasonCode')).text='ZZZ_INVALID'
  elif field=='period':doc.find(cac('InvoicePeriod')+'/'+cbc('DescriptionCode')).text='ZZZ_INVALID'
  else:supplier.find(cbc('EndpointID')).set('schemeID','ZZZ_INVALID')
 else:raise ValueError('No mutation for '+rid)

xml_dir=Path('tests/Conformance/generated/peppol-national-rule-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);groups=[]
for kind in ('invoice','creditnote'):
 rows=[]
 for rid in plans:
  if rid not in rules:rows.append({'id':rid,'status':'not_materialized','reason':'target ID absent from pinned source'});continue
  if rid.endswith(('P0100','P0112')) and kind!='invoice' or rid.endswith(('P0101','R080')) and kind!='creditnote':rows.append({'id':rid,'status':'not_materialized','reason':'rule is restricted to the other UBL document syntax'});continue
  try:
   positive=ubl.seed(kind);prepare(positive,rid,kind);negative_doc=copy.deepcopy(positive);negative(negative_doc,rid,kind);p=ET.tostring(positive,encoding='utf-8',xml_declaration=True);n=ET.tostring(negative_doc,encoding='utf-8',xml_declaration=True)
  except (ValueError,AttributeError,TypeError,KeyError) as error:rows.append({'id':rid,'status':'not_materialized','reason':str(error)});continue
  ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);r=rules[rid]
  rows.append({'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':r['context_hash'],'predicate_sha256':r['predicate_hash'],'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':'warning' if r['flag']=='warning' else 'error'},'qualification':'Project-authored full UBL documents with a targeted source context and mutation; XSD validity, context activation and actual diagnostics require #81 replay.'})
 groups.append({'profile':'peppol-bis-billing-'+kind,'family':'peppol','kind':kind,'document_identifier':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','rules':rows})
Path('docs/validation/inventories/peppol-national-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':groups},indent=2)+'\n')
