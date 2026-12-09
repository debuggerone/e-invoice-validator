#!/usr/bin/env python3
"""Generate synthetic Greek and Italian Peppol national candidates."""
import json,hashlib,copy,importlib.util,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);s='{http://purl.oclc.org/dsdl/schematron}';data=Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch').read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/PEPPOL-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned source hash mismatch')
rules={}
for node in ET.fromstring(data).iter(s+'rule'):
 for x in node.findall(s+'assert'):
  if x.get('id'):rules[x.get('id')]=(node,x)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x);plans=['IT-R-001','IT-R-002','IT-R-003','IT-R-004']+['GR-R-001-'+str(i) for i in range(1,8)]+['GR-R-002','GR-S-011','GR-R-003','GR-R-004-1','GR-S-008-1','GR-R-008-2','GR-R-004-2','GR-R-008-3','GR-R-005','GR-R-009','GR-R-006','GR-R-010'];path=Path('docs/validation/inventories/peppol-national-static-candidates.json');report=json.loads(path.read_text());xml_dir=Path('tests/Conformance/generated/peppol-national-rule-corpus/xml')
for group in report['profiles']:
 kind=group['kind']
 for rid in plans:
  pos=ubl.seed(kind);supplier=pos.find(cac('AccountingSupplierParty')+'/'+cac('Party'));buyer=pos.find(cac('AccountingCustomerParty')+'/'+cac('Party'));country=rid[:2]
  for party in (supplier,buyer):
   party.find(cac('PostalAddress')+'/'+cac('Country')+'/'+cbc('IdentificationCode')).text=country
   if country=='GR':party.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='EL123456783';endpoint=party.find(cbc('EndpointID'));endpoint.set('schemeID','9933');endpoint.text='123456783'
   else:party.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='IT00000000000'
  if country=='GR':
   pos.find(cbc('ID')).text='123456783|01/01/2026|1|1.1|SERIES|1'
   for description,value in (('##M.AR.K##','12345'),('##INVOICE|URL##','REF')):
    ref=ET.Element(cac('AdditionalDocumentReference'));ubl.add(ref,B,'ID',value);ubl.add(ref,B,'DocumentDescription',description)
    if description=='##INVOICE|URL##':external=ubl.add(ubl.add(ref,C,'Attachment'),C,'ExternalReference');ubl.add(external,B,'URI','https://example.invalid/invoice')
    ubl.insert_before(pos,ref,cac('AccountingSupplierParty'))
  if rid=='IT-R-001':
   other=ET.Element(cac('PartyTaxScheme'));ubl.add(other,B,'CompanyID','12345678901');ubl.add(ubl.add(other,C,'TaxScheme'),B,'ID','TAX');ubl.insert_before(supplier,other,cac('PartyLegalEntity'))
  neg=copy.deepcopy(pos);supplier=neg.find(cac('AccountingSupplierParty')+'/'+cac('Party'));buyer=neg.find(cac('AccountingCustomerParty')+'/'+cac('Party'))
  if rid.startswith('GR-R-001-'):
   index=int(rid[-1]);parts=neg.find(cbc('ID')).text.split('|');
   if index==1:parts.pop()
   else:parts[index-2]=['000000000','wrong-date','-1','invalid','',''][index-2]
   neg.find(cbc('ID')).text='|'.join(parts)
  elif rid in ('GR-R-002','GR-R-005'):
   party=supplier if rid.endswith('002') else buyer;party.find(cac('PartyName')+'/'+cbc('Name')).text=''
  elif rid in ('GR-S-011','GR-R-003'):supplier.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='EL123456780'
  elif rid=='GR-R-006':buyer.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='EL123456780'
  elif rid in ('GR-R-009','GR-R-010'):(supplier if rid.endswith('009') else buyer).find(cbc('EndpointID')).text='123456780'
  elif rid in ('GR-R-004-1','GR-S-008-1'):
   description='##M.AR.K##' if rid.endswith('004-1') else '##INVOICE|URL##'
   for ref in neg.findall(cac('AdditionalDocumentReference')):
    if ref.find(cbc('DocumentDescription')).text==description:neg.remove(ref);break
  elif rid=='GR-R-008-2':
   for ref in neg.findall(cac('AdditionalDocumentReference')):
    if ref.find(cbc('DocumentDescription')).text=='##INVOICE|URL##':ubl.insert_before(neg,copy.deepcopy(ref),cac('AccountingSupplierParty'));break
  elif rid=='GR-R-004-2':
   for ref in neg.findall(cac('AdditionalDocumentReference')):
    if ref.find(cbc('DocumentDescription')).text=='##M.AR.K##':ref.find(cbc('ID')).text='0';break
  elif rid=='GR-R-008-3':
   for ref in neg.findall(cac('AdditionalDocumentReference')):
    if ref.find(cbc('DocumentDescription')).text=='##INVOICE|URL##':ref.find(cac('Attachment')+'/'+cac('ExternalReference')+'/'+cbc('URI')).text='';break
  elif rid=='IT-R-001':supplier.findall(cac('PartyTaxScheme'))[-1].find(cbc('CompanyID')).text='bad'
  else:
   address=supplier.find(cac('PostalAddress'));tag={'IT-R-002':'StreetName','IT-R-003':'CityName','IT-R-004':'PostalZone'}[rid];address.remove(address.find(cbc(tag)))
  context,assertion=rules[rid];refs=[]
  for doc in (pos,neg):
   content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(content);target=xml_dir/(digest+'.xml');target.write_bytes(content);refs.append({'path':str(target),'sha256':digest})
  refs[1]['severity']='warning' if assertion.get('flag')=='warning' else 'error';row={'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'Project-authored national context candidate; schema validity, selector activation, TIN and actual diagnostics await CI (#81).'};group['rules']=[r for r in group['rules'] if r['id']!=rid];group['rules'].append(row)
path.write_text(json.dumps(report,indent=2)+'\n')
