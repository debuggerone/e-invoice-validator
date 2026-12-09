#!/usr/bin/env python3
"""Build activated UBL structural-rule contexts with project-authored documents.

Uses the pinned source ID and schema ordering; outputs provisional static XML only.
"""
import collections,copy,hashlib,importlib.util,json,re
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();S='{http://purl.oclc.org/dsdl/schematron}'
spec=importlib.util.spec_from_file_location('ubl_schema',Path('scripts/materialize-ubl-cr-corpus.py'));schema=importlib.util.module_from_spec(spec);spec.loader.exec_module(schema)
spec=importlib.util.spec_from_file_location('ubl_seed',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)
cac=lambda x:ubl.q(ubl.C,x);cbc=lambda x:ubl.q(ubl.B,x)
plans=('UBL-SR-04','UBL-SR-07','UBL-SR-12','UBL-SR-13','UBL-SR-18','UBL-SR-19','UBL-SR-20','UBL-SR-21','UBL-SR-25','UBL-SR-29','UBL-SR-30','UBL-SR-31','UBL-SR-42','UBL-SR-43','UBL-SR-44','UBL-SR-46','UBL-SR-47','UBL-SR-51','UBL-SR-53','UBL-SR-57','UBL-SR-58','UBL-SR-59')

def add(parent,tag,text=None,**attrs):
 node=schema.insert_ordered(parent,tag)
 if text is not None:node.text=text
 for k,v in attrs.items():node.set(k,v)
 return node

def clone(parent,node):
 placeholder=schema.insert_ordered(parent,node.tag);index=list(parent).index(placeholder);parent.remove(placeholder);parent.insert(index,copy.deepcopy(node))

def setup(doc,rid,kind):
 supplier=doc.find(cac('AccountingSupplierParty')+'/'+cac('Party'));customer=doc.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=doc.find(cac('PaymentMeans'))
 if rid in ('UBL-SR-04','UBL-SR-43'):
  ref=add(doc,cac('AdditionalDocumentReference'));add(ref,cbc('ID'),'DOC-1');add(ref,cbc('DocumentTypeCode'),'130')
 if rid=='UBL-SR-07':
  ref=add(doc,cac('BillingReference'));original=add(ref,cac('InvoiceDocumentReference'));add(original,cbc('ID'),'ORIGINAL-1')
 if rid in ('UBL-SR-13','UBL-SR-42'):
  tax=copy.deepcopy(supplier.find(cac('PartyTaxScheme')));tax.find(cac('TaxScheme')+'/'+cbc('ID')).text='GST';placeholder=schema.insert_ordered(supplier,tax.tag);idx=list(supplier).index(placeholder);supplier.remove(placeholder);supplier.insert(idx,tax)
 if rid in ('UBL-SR-19','UBL-SR-20','UBL-SR-21'):
  payee=add(doc,cac('PayeeParty'));ident=add(payee,cac('PartyIdentification'));add(ident,cbc('ID'),'1234567890123',schemeID='0088');name=add(payee,cac('PartyName'));add(name,cbc('Name'),'Different Payee');legal=add(payee,cac('PartyLegalEntity'));add(legal,cbc('RegistrationName'),'Different Payee');add(legal,cbc('CompanyID'),'PAYEE-123')
 if rid=='UBL-SR-25':
  delivery=add(doc,cac('Delivery'));party=add(delivery,cac('DeliveryParty'));name=add(party,cac('PartyName'));add(name,cbc('Name'),'Different Delivery Party')
 if rid=='UBL-SR-29':
  ident=add(supplier,cac('PartyIdentification'));add(ident,cbc('ID'),'CREDITOR-1',schemeID='SEPA')
 if rid in ('UBL-SR-30','UBL-SR-31'):
  _,_=ubl.target(doc,kind,'allowance' if rid.endswith('30') else 'charge');allowance=doc.find(cac('AllowanceCharge'));add(allowance,cbc('AllowanceChargeReason'),'Synthetic adjustment')
 if rid=='UBL-SR-44':add(payment,cbc('PaymentID'),'PAYMENT-1')
 if rid=='UBL-SR-46':payment.find(cbc('PaymentMeansCode')).set('name','Synthetic payment method')
 if rid=='UBL-SR-51':
  address=supplier.find(cac('PostalAddress'));line=add(address,cac('AddressLine'));add(line,cbc('Line'),'Synthetic address line')
 if rid=='UBL-SR-58':
  account=payment.find(cac('PayeeFinancialAccount'));branch=add(account,cac('FinancialInstitutionBranch'));add(branch,cbc('ID'),'BRANCH-1')

def mutate(doc,rid):
 supplier=doc.find(cac('AccountingSupplierParty')+'/'+cac('Party'));customer=doc.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=doc.find(cac('PaymentMeans'))
 if rid in ('UBL-SR-04','UBL-SR-42','UBL-SR-44','UBL-SR-46','UBL-SR-47','UBL-SR-57'):
  if rid=='UBL-SR-04':parent,node=doc,doc.find(cac('AdditionalDocumentReference'))
  elif rid=='UBL-SR-42':parent,node=supplier,supplier.findall(cac('PartyTaxScheme'))[-1]
  elif rid=='UBL-SR-44':parent,node=payment,payment.find(cbc('PaymentID'))
  elif rid in ('UBL-SR-46','UBL-SR-47'):parent,node=doc,payment
  else:parent,node=supplier,supplier.find(cac('PartyLegalEntity'))
  clone(parent,node)
  if rid=='UBL-SR-44':payment.findall(cbc('PaymentID'))[-1].text='PAYMENT-2'
  if rid=='UBL-SR-47':doc.findall(cac('PaymentMeans'))[-1].find(cbc('PaymentMeansCode')).text='58'
 elif rid=='UBL-SR-07':
  ref=doc.find(cac('BillingReference'));ref.remove(ref.find(cac('InvoiceDocumentReference')))
 elif rid in ('UBL-SR-12','UBL-SR-13','UBL-SR-18'):
  party=customer if rid=='UBL-SR-18' else supplier;taxes=party.findall(cac('PartyTaxScheme'));tax=taxes[-1] if rid=='UBL-SR-13' else taxes[0];clone(party,tax)
 elif rid in ('UBL-SR-19','UBL-SR-20','UBL-SR-21'):
  payee=doc.find(cac('PayeeParty'));tag={'UBL-SR-19':'PartyName','UBL-SR-20':'PartyIdentification','UBL-SR-21':'PartyLegalEntity'}[rid];clone(payee,payee.find(cac(tag)))
 elif rid=='UBL-SR-25':party=doc.find(cac('Delivery')+'/'+cac('DeliveryParty'));party.remove(party.find(cac('PartyName')))
 elif rid=='UBL-SR-29':
  ident=ET.Element(cac('PartyIdentification'));ubl.add(ident,ubl.B,'ID','CREDITOR-2',schemeID='SEPA');placeholder=schema.insert_ordered(customer,ident.tag);index=list(customer).index(placeholder);customer.remove(placeholder);customer.insert(index,ident)
 elif rid in ('UBL-SR-30','UBL-SR-31'):allowance=doc.find(cac('AllowanceCharge'));clone(allowance,allowance.find(cbc('AllowanceChargeReason')))
 elif rid=='UBL-SR-43':doc.find(cac('AdditionalDocumentReference')+'/'+cbc('DocumentTypeCode')).text='999'
 elif rid=='UBL-SR-51':address=supplier.find(cac('PostalAddress'));clone(address,address.find(cac('AddressLine')))
 elif rid=='UBL-SR-53':tax=supplier.find(cac('PartyTaxScheme'));tax.remove(tax.find(cbc('CompanyID')))
 elif rid=='UBL-SR-58':branch=payment.find(cac('PayeeFinancialAccount')+'/'+cac('FinancialInstitutionBranch'));branch.remove(branch.find(cbc('ID')))
 elif rid=='UBL-SR-59':account=payment.find(cac('PayeeFinancialAccount'));account.remove(account.find(cbc('ID')))
 else:raise ValueError('unsupported explicit structural scenario')

scenarios=[]
for kind in ('invoice','creditnote'):
 scenarios.append({'folder':'en16931-ubl-'+kind,'kind':kind,'family':'en16931','id':'urn:cen.eu:en16931:2017','version':'1.3.17'})
 scenarios.append({'folder':'peppol-bis-billing-'+kind,'kind':kind,'family':'peppol','id':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','version':'3.0.22'})
for item in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
 if item['syntax']=='cii':continue
 kind='creditnote' if item['syntax']=='ubl-creditnote' else 'invoice';scenarios.append({'folder':re.sub('[^a-z0-9]+','-',item['name'].lower()).strip('-'),'kind':kind,'family':'xrechnung','id':item['document_identifiers'][0],'version':'1.3.16','overrides':{x['rule_id']:x['level'] for x in item['severity_overrides']}})
xml_dir=Path('tests/Conformance/generated/ubl-sr-context-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[]
for scenario in scenarios:
 family=scenario['family'];kind=scenario['kind'];version=scenario['version']
 if family=='peppol':
  source_path='rules/sch/CEN-EN16931-UBL.sch';source_data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());expected=next(x['sha256'] for x in lock['files'] if x['path']==source_path)
  if sha(source_data)!=expected:raise ValueError('Pinned Peppol source SHA mismatch')
 else:source_data,source_path=schema.source_release('ubl',version)
 available={}
 for rule in ET.fromstring(source_data).iter(S+'rule'):
  for n in rule.findall(S+'assert'):
   if n.get('id') in plans:available[n.get('id')]={'id':n.get('id'),'context':rule.get('context',''),'test':n.get('test',''),'severity':n.get('flag') or n.get('role') or 'fatal'}
 entries=[]
 for rid in plans:
  if rid not in available:entries.append({'id':rid,'status':'not_materialized','reason':'target ID absent from this source version'});continue
  row=available[rid]
  try:
   positive=ubl.seed(kind);positive.find(cbc('CustomizationID')).text=scenario['id'];positive.find(cbc('ProfileID')).text='urn:cen.eu:en16931:2017' if family=='en16931' else 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0';setup(positive,rid,kind);negative=copy.deepcopy(positive);mutate(negative,rid);p=ET.tostring(positive,encoding='utf-8',xml_declaration=True);n=ET.tostring(negative,encoding='utf-8',xml_declaration=True)
  except (ValueError,TypeError,KeyError,AttributeError) as error:entries.append({'id':rid,'status':'not_materialized','reason':str(error)});continue
  ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);severity=scenario.get('overrides',{}).get(rid,'warning' if row['severity']=='warning' else 'error').replace('fatal','error')
  entries.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(source_data),'context_sha256':sha(row['context'].encode()),'predicate_sha256':sha(row['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity},'qualification':'Synthetic full UBL documents with explicit source context and XSD-ordered group insertion; schema validity, interactions and outcomes require #81 replay.'})
 results.append({'profile':scenario['folder'],'family':family,'kind':kind,'document_identifier':scenario['id'],'schema_assets':schema.schema_hashes,'rules':entries})
Path('docs/validation/inventories/ubl-sr-context-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')
