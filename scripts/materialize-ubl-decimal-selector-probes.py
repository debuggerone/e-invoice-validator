#!/usr/bin/env python3
"""Preserve native probes for UBL decimal selectors and BR-CO-03.

BR-DEC-13/15 use a relative currency child of a simple-content TaxAmount in
CEN 1.3.16. Negative XML deliberately violates XSD to make that child exist;
the replay must prove both the XSD stop and the original rule diagnostic.
"""
import copy,hashlib,importlib.util,json,sys,xml.etree.ElementTree as ET
from pathlib import Path
sys.path.insert(0,str(Path('scripts').resolve()));from xrechnung_fixture_context import SchemaOrder,complete
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);schema=SchemaOrder(Path('var/kosit-witness-source/config/resources'));ns='{http://purl.oclc.org/dsdl/schematron}';source_path=Path('var/upstream/peppol/CEN-EN16931-UBL.sch');source_data=source_path.read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/CEN-EN16931-UBL.sch'))
if sha(source_data)!=source['sha256']:raise ValueError('Pinned rule source mismatch')
rules={}
for node in ET.fromstring(source_data).iter(ns+'rule'):
 for x in node.findall(ns+'assert'):
  if x.get('id'):rules[x.get('id')]=(node,x)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x);out=Path('tests/Conformance/generated/ubl-decimal-selector-probes/xml');out.mkdir(parents=True,exist_ok=True);groups=[];base=json.loads(Path('docs/validation/inventories/scenario-business-static-candidates.json').read_text())
for group in base['profiles']:
 name=group.get('profile','');kind='creditnote' if name.endswith('creditnote') else 'invoice' if name.endswith('invoice') else None
 if kind is None or group.get('family') not in ('peppol','xrechnung'):continue
 rows=[]
 for rid in ('BR-CO-03','BR-DEC-13','BR-DEC-15'):
  pos=ubl.seed(kind);identity=group['document_identifier'];pos.find(cbc('CustomizationID')).text=identity
  if group['family']=='xrechnung':pos=ET.fromstring(complete(schema,ET.tostring(pos), '#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_' in identity))
  neg=copy.deepcopy(pos)
  if rid=='BR-CO-03':
   point=ET.Element(cbc('TaxPointDate'));point.text='2026-01-01';ubl.insert_before(neg,point,cbc('CreditNoteTypeCode') if kind=='creditnote' else cbc('DocumentCurrencyCode'));period=neg.find(cac('InvoicePeriod'));code=ET.Element(cbc('DescriptionCode'));code.text='3';period.append(code)
  else:
   amount=neg.find(cac('TaxTotal')+'/'+cbc('TaxAmount'));amount.text='19.001';amount.set('currencyID','');ET.SubElement(amount,cbc('DocumentCurrencyCode' if rid=='BR-DEC-13' else 'TaxCurrencyCode'))
  refs=[]
  for doc in (pos,neg):
   raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(raw);file=out/(digest+'.xml');file.write_bytes(raw);refs.append({'path':str(file),'sha256':digest})
  context,assertion=rules[rid];refs[1]['severity']='warning' if assertion.get('flag')=='warning' else 'error'
  if rid!='BR-CO-03':refs[1]['expected_stage']='xsd'
  rows.append({'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'BR-DEC negative is intentionally XSD-invalid to reach the original relative currency selector; replay must additionally observe the exact rule in the original stylesheet. No outcome is assumed.' if rid!='BR-CO-03' else 'Rule-targeted tax-point and invoice-period conflict; actual outcomes await central replay.'})
 groups.append({k:v for k,v in group.items() if k!='rules'}|{'rules':rows})
Path('docs/validation/inventories/ubl-decimal-selector-probes.json').write_text(json.dumps({'schema_version':1,'profiles':groups},indent=2)+'\n')
