#!/usr/bin/env python3
"""Create remaining Peppol common and selector rule candidates."""
import json,hashlib,copy,importlib.util,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);s='{http://purl.oclc.org/dsdl/schematron}';source_path=Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch');data=source_path.read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/PEPPOL-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned source hash mismatch')
rules={}
for node in ET.fromstring(data).iter(s+'rule'):
 for x in node.findall(s+'assert'):
  if x.get('id'):rules[x.get('id')]=(node,x)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x);plans=('PEPPOL-EN16931-F001','PEPPOL-EN16931-R001','PEPPOL-EN16931-R004','PEPPOL-EN16931-R007','PEPPOL-EN16931-R008','PEPPOL-EN16931-R041','PEPPOL-EN16931-R042','PEPPOL-COMMON-R056-2');path=Path('docs/validation/inventories/peppol-national-static-candidates.json');report=json.loads(path.read_text());xml_dir=Path('tests/Conformance/generated/peppol-national-rule-corpus/xml')
for group in report['profiles']:
 kind=group['kind']
 for rid in plans:
  pos=ubl.seed(kind)
  if rid.endswith(('R041','R042')):
   ubl.target(pos,kind,'allowance');node=pos.find(cac('AllowanceCharge'));factor=ET.Element(cbc('MultiplierFactorNumeric'));factor.text='10';ubl.insert_before(node,factor,cbc('Amount'));base=ET.Element(cbc('BaseAmount'),{'currencyID':'EUR'});base.text='100';ubl.insert_before(node,base,cac('TaxCategory'))
  if rid.endswith('R048'):
   party=pos.find(cac('AccountingSupplierParty')+'/'+cac('Party'));party.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='IT00000000000'
  if rid.endswith('R056-2'):
   party=pos.find(cac('AccountingSupplierParty')+'/'+cac('Party'));party.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='NL123456789B01'
  neg=copy.deepcopy(pos)
  if rid.endswith('F001'):neg.find(cbc('IssueDate')).text='20260101'
  elif rid.endswith('R001'):neg.remove(neg.find(cbc('ProfileID')))
  elif rid.endswith('R004'):neg.find(cbc('CustomizationID')).text+='::bad'
  elif rid.endswith('R007'):neg.find(cbc('ProfileID')).text='urn:unknown:process'
  elif rid.endswith('R008'):node=ET.Element(cbc('Note'));node.text='';ubl.insert_before(neg,node,cbc('DocumentCurrencyCode'))
  elif rid.endswith('R041'):node=neg.find(cac('AllowanceCharge'));node.remove(node.find(cbc('BaseAmount')))
  elif rid.endswith('R042'):node=neg.find(cac('AllowanceCharge'));node.remove(node.find(cbc('MultiplierFactorNumeric')))
  elif rid.endswith('R048'):neg.find(cac('AccountingSupplierParty')+'/'+cac('Party')+'/'+cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='IT00000000001'
  else:neg.find(cac('AccountingSupplierParty')+'/'+cac('Party')+'/'+cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='NLbad'
  context,assertion=rules[rid];refs=[]
  for doc in (pos,neg):
   content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(content);target=xml_dir/(digest+'.xml');target.write_bytes(content);refs.append({'path':str(target),'sha256':digest})
  refs[1]['severity']='warning' if assertion.get('flag')=='warning' else 'error'
  if rid.endswith(('R001','R004','R007')):refs[1]['expected_stage']='profile'
  if rid.endswith('F001'):refs[1]['expected_stage']='xsd'
  row={'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'Project-authored targeted candidate; profile/schema selection and actual diagnostics await CI (#81).'};group['rules']=[r for r in group['rules'] if r['id']!=rid];group['rules'].append(row)
path.write_text(json.dumps(report,indent=2)+'\n')
