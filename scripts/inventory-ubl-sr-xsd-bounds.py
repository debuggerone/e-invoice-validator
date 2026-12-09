#!/usr/bin/env python3
"""Capture conservative static XSD upper bounds for simple UBL count rules.

Does not validate documents or execute rules. XPath text remains private.
"""
import collections,hashlib,importlib.util,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();S='{http://purl.oclc.org/dsdl/schematron}'
spec=importlib.util.spec_from_file_location('ubl_schema',Path('scripts/materialize-ubl-cr-corpus.py'));schema=importlib.util.module_from_spec(spec);spec.loader.exec_module(schema)
Q=r'(?:cac|cbc):[A-Za-z_][\w.-]*';path=Q+r'(?:/'+Q+r')*';predicate=re.compile(r'^\(?\s*count\(\s*('+path+r')\s*\)\s*<=\s*1\s*\)?$');simple_context=re.compile(r'^'+path+r'$')
scenarios=[]
for kind in ('invoice','creditnote'):
 scenarios.append({'folder':'en16931-ubl-'+kind,'kind':kind,'family':'en16931','id':'urn:cen.eu:en16931:2017','version':'1.3.17'})
 scenarios.append({'folder':'peppol-bis-billing-'+kind,'kind':kind,'family':'peppol','id':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','version':'3.0.22'})
for s in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
 if s['syntax']=='cii':continue
 kind='creditnote' if s['syntax']=='ubl-creditnote' else 'invoice';scenarios.append({'folder':re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-'),'kind':kind,'family':'xrechnung','id':s['document_identifiers'][0],'version':'1.3.16'})
results=[]
for scenario in scenarios:
 if scenario['family']=='peppol':source_path='rules/sch/CEN-EN16931-UBL.sch';data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes()
 else:data,source_path=schema.source_release('ubl',scenario['version'])
 proofs=[]
 for rule in ET.fromstring(data).iter(S+'rule'):
  context=' '.join((rule.get('context') or '').split())
  for n in rule.findall(S+'assert'):
   rid=n.get('id') or '';m=predicate.fullmatch((n.get('test') or '').strip())
   if not rid.startswith('UBL-SR-') or not m:continue
   if context=='/ubl:Invoice | /cn:CreditNote':node=ET.Element('{'+schema.NS['ubl' if scenario['kind']=='invoice' else 'cn']+'}'+('Invoice' if scenario['kind']=='invoice' else 'CreditNote'))
   elif simple_context.fullmatch(context):node=ET.Element(schema.expand(context.split('/')[-1]))
   elif context=='cac:InvoiceLine | cac:CreditNoteLine':node=ET.Element(schema.expand('cac:InvoiceLine' if scenario['kind']=='invoice' else 'cac:CreditNoteLine'))
   else:continue
   maxima=[];unsupported=False
   for token in m.group(1).split('/'):
    tag=schema.expand(token)
    try:members=schema.content_model(node)
    except ValueError:unsupported=True;break
    entry=next((x for x in members if x['tag']==tag),None)
    if entry is None:maxima.append(0);break
    if entry['max']=='unbounded':unsupported=True;break
    maxima.append(int(entry['max']));node=ET.Element(tag)
   if not unsupported and maxima and all(n<=1 for n in maxima):
    proofs.append({'id':rid,'source_path':source_path,'source_sha256':sha(data),'context_sha256':sha(context.encode()),'predicate_sha256':sha((n.get('test') or '').encode()),'max_occurs_by_step':maxima,'status':'negative_excluded_by_xsd','reason':'Every selected path segment has XSD maximum occurrence at most one (or is absent); an XSD-valid context cannot exceed the rule limit.'})
 results.append({'profile':scenario['folder'],'document_identifier':scenario['id'],'schema_archive_sha256':sha(schema.schema_zip.read_bytes()),'schema_assets':schema.schema_hashes,'proofs':proofs})
Path('docs/validation/inventories/ubl-sr-xsd-bounds.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')
