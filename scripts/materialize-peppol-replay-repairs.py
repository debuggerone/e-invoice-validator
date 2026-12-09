#!/usr/bin/env python3
"""Replace observed rule-specific negative gaps with explicit source-context candidates."""
import copy,hashlib,importlib.util,json,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);s='{http://purl.oclc.org/dsdl/schematron}';data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/CEN-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned source hash mismatch')
rules={}
for node in ET.fromstring(data).iter(s+'rule'):
 for x in node.findall(s+'assert'):
  if x.get('id'):rules[x.get('id')]=(node,x)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x);out=Path('tests/Conformance/generated/peppol-positive-repairs/xml');out.mkdir(parents=True,exist_ok=True);groups=[]
for kind in ('invoice','creditnote'):
 rows=[]
 for rid in ('BR-17','BR-55','BR-56','BR-CO-03','BR-DEC-13','BR-DEC-15'):
  pos=ubl.seed(kind)
  if rid=='BR-17':
   party=ET.Element(cac('PayeeParty'));ubl.add(ubl.add(party,C,'PartyName'),B,'Name','Different payee');ubl.insert_before(pos,party,cac('PaymentMeans'))
  elif rid=='BR-55':
   ref=ET.Element(cac('BillingReference'));ubl.add(ubl.add(ref,C,'InvoiceDocumentReference'),B,'ID','ORIGINAL');ubl.insert_before(pos,ref,cac('AccountingSupplierParty'))
  elif rid=='BR-56':
   party=ET.Element(cac('TaxRepresentativeParty'));tax=ubl.add(party,C,'PartyTaxScheme');ubl.add(tax,B,'CompanyID','DE123456789');ubl.add(ubl.add(tax,C,'TaxScheme'),B,'ID','VAT');ubl.insert_before(pos,party,cac('PaymentMeans'))
  elif rid=='BR-DEC-15':
   currency=ET.Element(cbc('TaxCurrencyCode'));currency.text='USD';ubl.insert_before(pos,currency,cbc('BuyerReference'));tax=ET.Element(cac('TaxTotal'));ubl.add(tax,B,'TaxAmount','19.00',currencyID='USD');ubl.insert_before(pos,tax,cac('LegalMonetaryTotal'))
  neg=copy.deepcopy(pos)
  if rid=='BR-17':neg.find(cac('PayeeParty')+'/'+cac('PartyName')+'/'+cbc('Name')).text='Example Seller GmbH'
  elif rid=='BR-55':
   doc=neg.find(cac('BillingReference')+'/'+cac('InvoiceDocumentReference'));doc.remove(doc.find(cbc('ID')))
  elif rid=='BR-56':
   tax=neg.find(cac('TaxRepresentativeParty')+'/'+cac('PartyTaxScheme'));tax.remove(tax.find(cbc('CompanyID')))
  elif rid=='BR-CO-03':
   point=ET.Element(cbc('TaxPointDate'));point.text='2026-01-01';ubl.insert_before(neg,point,cbc('CreditNoteTypeCode') if kind=='creditnote' else cbc('DocumentCurrencyCode'));period=neg.find(cac('InvoicePeriod'));code=ET.Element(cbc('DescriptionCode'));code.text='3';period.append(code)
  elif rid=='BR-DEC-13':neg.find(cac('TaxTotal')+'/'+cbc('TaxAmount')).text='19.001'
  else:neg.findall(cac('TaxTotal'))[-1].find(cbc('TaxAmount')).text='19.001'
  refs=[]
  for doc in (pos,neg):
   raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(raw);file=out/(digest+'.xml');file.write_bytes(raw);refs.append({'path':str(file),'sha256':digest})
  context,assertion=rules[rid];refs[1]['severity']='warning' if assertion.get('flag')=='warning' else 'error'
  if rid=='BR-55':refs[1]['expected_stage']='rule-or-schema'
  rows.append({'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'Project-authored rule-context repair of observed CI mismatch; schema and rule outcome remain to be verified.'})
 groups.append({'profile':'peppol-bis-billing-'+kind,'family':'peppol','kind':kind,'document_identifier':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','rules':rows})
Path('docs/validation/inventories/peppol-replay-repairs.json').write_text(json.dumps({'schema_version':1,'profiles':groups},indent=2)+'\n')
