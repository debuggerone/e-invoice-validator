#!/usr/bin/env python3
"""Create opposite-root Peppol type-code leaf candidates in UBL ExtensionContent."""
import json,hashlib,copy,importlib.util,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);s='{http://purl.oclc.org/dsdl/schematron}';data=Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch').read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/PEPPOL-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned source hash mismatch')
rules={}
for node in ET.fromstring(data).iter(s+'rule'):
 for x in node.findall(s+'assert'):
  if x.get('id'):rules[x.get('id')]=(node,x)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x);ext='{urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2}';path=Path('docs/validation/inventories/peppol-national-static-candidates.json');report=json.loads(path.read_text());xml_dir=Path('tests/Conformance/generated/peppol-national-rule-corpus/xml')
for group in report['profiles']:
 kind=group['kind'];plans=('PEPPOL-EN16931-P0101',) if kind=='invoice' else ('PEPPOL-EN16931-P0100','PEPPOL-EN16931-P0112')
 for rid in plans:
  pos=ubl.seed(kind)
  if rid.endswith('P0112'):
   for name in ('AccountingSupplierParty','AccountingCustomerParty'):
    party=pos.find(cac(name)+'/'+cac('Party'));party.find(cac('PostalAddress')+'/'+cac('Country')+'/'+cbc('IdentificationCode')).text='GB';party.find(cac('PartyTaxScheme')+'/'+cbc('CompanyID')).text='GB123456789'
  extensions=ET.Element(ext+'UBLExtensions');extension=ET.SubElement(extensions,ext+'UBLExtension');content=ET.SubElement(extension,ext+'ExtensionContent');tag='CreditNoteTypeCode' if rid.endswith('P0101') else 'InvoiceTypeCode';leaf=ET.SubElement(content,cbc(tag));leaf.text='381' if tag=='CreditNoteTypeCode' else '380';pos.insert(0,extensions);neg=copy.deepcopy(pos);neg.find('./'+ext+'UBLExtensions/'+ext+'UBLExtension/'+ext+'ExtensionContent/'+cbc(tag)).text='384' if rid.endswith('P0112') else '999'
  context,assertion=rules[rid];refs=[]
  for doc in (pos,neg):
   payload=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(payload);target=xml_dir/(digest+'.xml');target.write_bytes(payload);refs.append({'path':str(target),'sha256':digest})
  refs[1].update(severity='warning' if assertion.get('flag')=='warning' else 'error',expected_stage='rule-or-schema');row={'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'Project-authored opposite-root leaf in UBL ExtensionContent; wildcard schema acceptance, context firing and outcome require central replay (#81). P0112 uses non-DE parties.'};group['rules']=[r for r in group['rules'] if r['id']!=rid];group['rules'].append(row)
path.write_text(json.dumps(report,indent=2)+'\n')
