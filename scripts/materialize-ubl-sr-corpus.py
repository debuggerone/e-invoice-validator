#!/usr/bin/env python3
"""Construct synthetic UBL count-rule pairs using pinned XSD sequence metadata.

No schema or validator executes here; manifest expectations remain provisional.
"""
import collections,copy,hashlib,importlib.util,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();S='{http://purl.oclc.org/dsdl/schematron}'
spec=importlib.util.spec_from_file_location('ubl_schema',Path('scripts/materialize-ubl-cr-corpus.py'));schema=importlib.util.module_from_spec(spec);spec.loader.exec_module(schema)
spec=importlib.util.spec_from_file_location('ubl_seed',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)
Q=r'(?:cac|cbc):[A-Za-z_][\w.-]*';path=Q+r'(?:/'+Q+r')*';predicate=re.compile(r'^\(?\s*count\(\s*('+path+r')\s*\)\s*(<=|=)\s*1\s*\)?$');simple_context=re.compile(r'^'+path+r'$')
scenarios=[]
for kind in ('invoice','creditnote'):
 scenarios.append({'folder':'en16931-ubl-'+kind,'kind':kind,'family':'en16931','id':'urn:cen.eu:en16931:2017','version':'1.3.17'})
 scenarios.append({'folder':'peppol-bis-billing-'+kind,'kind':kind,'family':'peppol','id':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','version':'3.0.22'})
for scenario in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
 if scenario['syntax']=='cii':continue
 kind='creditnote' if scenario['syntax']=='ubl-creditnote' else 'invoice';folder=re.sub('[^a-z0-9]+','-',scenario['name'].lower()).strip('-')
 scenarios.append({'folder':folder,'kind':kind,'family':'xrechnung','id':scenario['document_identifiers'][0],'version':'1.3.16','overrides':{v['rule_id']:v['level'] for v in scenario['severity_overrides']}})
xml_dir=Path('tests/Conformance/generated/ubl-sr-shared-rule-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[]
for scenario in scenarios:
 family=scenario['family'];kind=scenario['kind'];version=scenario['version']
 if family=='peppol':
  source_path='rules/sch/CEN-EN16931-UBL.sch';source_data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());expected=next(x['sha256'] for x in lock['files'] if x['path']==source_path)
  if sha(source_data)!=expected:raise ValueError('Pinned Peppol source SHA mismatch')
 else:source_data,source_path=schema.source_release('ubl',version)
 document=ubl.seed(kind);document.find(ubl.q(ubl.B,'CustomizationID')).text=scenario['id'];document.find(ubl.q(ubl.B,'ProfileID')).text='urn:cen.eu:en16931:2017' if family=='en16931' else 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0';grouped=collections.defaultdict(list)
 for rule in ET.fromstring(source_data).iter(S+'rule'):
  for n in rule.findall(S+'assert'):
   if (n.get('id') or '').startswith('UBL-SR-'):grouped[n.get('id')].append({'id':n.get('id'),'context':rule.get('context',''),'test':n.get('test',''),'severity':n.get('flag') or n.get('role') or 'fatal'})
 entries=[]
 for rid,options in sorted(grouped.items()):
  chosen=None;reasons=[]
  for row in options:
   m=predicate.fullmatch(row['test'].strip());context=' '.join(row['context'].split())
   if not m:reasons.append('predicate is not a direct count(path) <= 1 or = 1 expression');continue
   steps=[schema.expand(x) for x in m.group(1).split('/')];operator=m.group(2)
   def locate(root):
    if context=='/ubl:Invoice | /cn:CreditNote':return [root]
    if context=='cac:InvoiceLine | cac:CreditNoteLine':return root.findall('./'+ubl.q(ubl.C,'InvoiceLine' if kind=='invoice' else 'CreditNoteLine'))
    if simple_context.fullmatch(context):return root.findall('.//'+('/'.join(schema.expand(x) for x in context.split('/'))))
    return []
   try:
    positive=copy.deepcopy(document);nodes=locate(positive)
    if not nodes and simple_context.fullmatch(context):
     tags=[schema.expand(x) for x in context.split('/')];schema.put_path(positive,tags);nodes=locate(positive)
    if not nodes:raise ValueError('selected context missing or unsupported in synthetic seed')
    if rid in ('UBL-SR-22','UBL-SR-23'):
     # This count context also activates the tax-representative business
     # requirements. Populate all mandatory parties before duplicating one.
     representative=nodes[0]
     for route,value in [('cac:PartyName/cbc:Name','Example tax representative'),('cac:PostalAddress/cac:Country/cbc:IdentificationCode','DE'),('cac:PartyTaxScheme/cbc:CompanyID','DE123456789'),('cac:PartyTaxScheme/cac:TaxScheme/cbc:ID','VAT')]:
      tags=[schema.expand(v) for v in route.split('/')];path='./'+'/'.join(tags)
      if representative.find(path) is None:schema.put_path(representative,tags)
      representative.find(path).text=value
    if any(len(n.findall('./'+'/'.join(steps)))>1 for n in nodes):raise ValueError('positive seed already exceeds count rule')
    active=nodes[0]
    if not active.findall('./'+'/'.join(steps)):schema.put_path(active,steps)
    nodes=locate(positive)
    if not nodes or any(len(n.findall('./'+'/'.join(steps)))>1 for n in nodes) or len(nodes[0].findall('./'+'/'.join(steps)))!=1:raise ValueError('positive selected count is not exactly one')
    negative=copy.deepcopy(positive);node=locate(negative)[0];edges=[]
    for tag in steps:
     member=next((x for x in schema.content_model(node) if x['tag']==tag),None)
     if member is None:raise ValueError('count path absent from selected XSD content model')
     child=node.find(tag)
     if child is None:raise ValueError('count path missing after positive construction')
     edges.append((node,child,member));node=child
    changed=False
    if operator=='=':
     for parent,child,member in reversed(edges):
      if member['min']==0:parent.remove(child);changed=True;break
    if not changed:
     for parent,child,member in reversed(edges):
      maximum=member['max'];count=len(parent.findall(child.tag))
      if maximum=='unbounded' or int(maximum)>count:
       placeholder=schema.insert_ordered(parent,child.tag);index=list(parent).index(placeholder);parent.remove(placeholder);parent.insert(index,copy.deepcopy(child));changed=True;break
    if not changed:raise ValueError('XSD occurrence limits prevent count-changing mutation')
    p=ET.tostring(positive,encoding='utf-8',xml_declaration=True);n=ET.tostring(negative,encoding='utf-8',xml_declaration=True);chosen=(row,p,n);break
   except (ValueError,TypeError,KeyError,AttributeError) as error:reasons.append(str(error))
  if chosen is None:entries.append({'id':rid,'status':'not_materialized','reasons':sorted(set(reasons))});continue
  row,p,n=chosen;ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);severity=scenario.get('overrides',{}).get(rid,'warning' if row['severity']=='warning' else 'error').replace('fatal','error')
  entries.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(source_data),'context_sha256':sha(row['context'].encode()),'predicate_sha256':sha(row['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity},'qualification':'Synthetic full UBL count-rule candidate with an active simple context and XSD occurrence metadata; actual schema validity and diagnostics require #81 replay.'})
 results.append({'profile':scenario['folder'],'family':family,'kind':kind,'document_identifier':scenario['id'],'schema_assets':schema.schema_hashes,'rules':entries})
Path('docs/validation/inventories/ubl-sr-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')
