#!/usr/bin/env python3
"""Materialize simple source assertion pairs as complete, unverified XML candidates."""
import collections,copy,hashlib,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
S='{http://purl.oclc.org/dsdl/schematron}';sha=lambda b:hashlib.sha256(b).hexdigest()
NS={'ubl':'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2','cn':'urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2','cac':'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2','cbc':'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2','rsm':'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100','ram':'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100','udt':'urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100'}
name=r'(?:cac|cbc|rsm|ram|udt):[\w.-]+';path=name+r'(?:/'+name+r')*';context_re=re.compile(r'^/?/?'+path+r'$');exists_re=re.compile(r'^(?:exists\(\s*('+path+r')\s*\)|\(\s*('+path+r')\s*\))$');nonempty_re=re.compile(r'^normalize-space\(\s*('+path+r')\s*\)\s*!=\s*[\'\"]{2}$')
profiles=[('en16931-ubl-invoice','ubl','1.3.17','tests/Conformance/generated/en16931-ubl-invoice/baseline.xml'),('en16931-ubl-creditnote','ubl','1.3.17','tests/Conformance/generated/en16931-ubl-creditnote/baseline.xml'),('en16931-cii','cii','1.3.17','tests/fixtures/en16931-cii/reference-candidate.xml'),('xrechnung-ubl-invoice','ubl','1.3.16','tests/Conformance/generated/xrechnung-ubl-invoice/baseline.xml'),('xrechnung-ubl-creditnote','ubl','1.3.16','tests/Conformance/generated/xrechnung-ubl-creditnote/baseline.xml'),('xrechnung-cii','cii','1.3.16','tests/Conformance/generated/xrechnung-cii/baseline.xml')]
for profile,syntax,version,seed_name in profiles:
 seed_path=Path(seed_name);seed_bytes=seed_path.read_bytes();seed=ET.fromstring(seed_bytes);source_zip=Path(f'var/upstream/cen/en16931-{syntax}-{version}.zip');source_path=f'schematron/preprocessed/EN16931-{syntax.upper()}-validation-preprocessed.sch';sources=[]
 with zipfile.ZipFile(source_zip) as z:sources.append((source_path,z.read(source_path)))
 if profile.startswith('xrechnung'):
  with zipfile.ZipFile('var/upstream/xrechnung/xrechnung-schematron-2.6.0.zip') as z:
   p=f'schematron/{syntax}/XRechnung-{syntax.upper()}-validation.sch';sources.append((p,z.read(p)))
 overrides={}
 if profile.startswith('xrechnung'):
  scenario=json.loads((Path('docs/validation/inventories')/(profile+'-2026-08-31.json')).read_text())['scenario']
  overrides={e['rule_id']:e['level'] for e in scenario['report_level_overrides']}
 grouped=collections.defaultdict(list)
 for source_path,source_data in sources:
  for rule in ET.fromstring(source_data).iter(S+'rule'):
   for e in rule:
    if e.tag==S+'assert' and e.get('id'):grouped[e.get('id')].append((rule.get('context',''),e.get('test',''),e.get('flag') or e.get('role'),source_path,sha(source_data)))
 dest=Path('tests/Conformance/generated')/profile/'rule-direct';dest.mkdir(parents=True,exist_ok=True);cases=[];gaps=[]
 for rid,occ in sorted(grouped.items()):
  chosen=None;reasons=[]
  for context,test,flag,sp,source_hash in occ:
   if not context_re.fullmatch(context):reasons.append('context requires union, root selection, predicates, or functions');continue
   m=exists_re.fullmatch(test.strip());n=nonempty_re.fullmatch(test.strip())
   if not (m or n):reasons.append('predicate is not direct element existence or nonempty text');continue
   field=(m.group(1) or m.group(2)) if m else n.group(1)
   paths=seed.findall('.//'+context.lstrip('/'),NS)
   if len(paths)!=1:reasons.append('seed does not have exactly one matching context');continue
   targets=paths[0].findall(field,NS)
   if len(targets)!=1:reasons.append('seed does not have exactly one predicate field');continue
   if n and not (''.join(targets[0].itertext()).strip()):reasons.append('seed predicate field is empty');continue
   chosen=(context,field,'nonempty' if n else 'exists',flag,sp,source_hash,test);break
  if not chosen:gaps.append({'id':rid,'status':'not_materialized','reasons':sorted(set(reasons))});continue
  context,field,kind,flag,sp,source_hash,test=chosen
  for outcome in ('success','error'):
   doc=copy.deepcopy(seed)
   if outcome=='error':
    node=doc.findall('.//'+context.lstrip('/'),NS)[0];parent_path,_,leaf=field.rpartition('/');parent=node.find(parent_path,NS) if parent_path else node;target=parent.find(leaf,NS)
    if kind=='nonempty':target.text=''
    else:parent.remove(target)
   data=ET.tostring(doc,encoding='utf-8',xml_declaration=True);filename=rid+'-'+outcome+'.xml';(dest/filename).write_bytes(data)
   cases.append({'path':filename,'sha256':sha(data),'expectedRule':rid,'expectedRuleOutcome':outcome,'expectedSeverity':(overrides.get(rid, 'warning' if flag=='warning' else 'error').replace('fatal','error')) if outcome=='error' else None,'sourcePath':sp,'sourceSha256':source_hash,'sourceContextSha256':sha(context.encode()),'sourcePredicateSha256':sha(test.encode()),'seed':seed_name,'seedSha256':sha(seed_bytes),'verified':False,'qualification':'Candidate generated from the recorded seed; independently constructed expectation based on a unique context and direct predicate. Seed validity, profile selector, rule firing and schema stop behaviour await CI. Seed provenance and license still apply.'})
   if outcome=='error' and rid in ({'BR-26'} if syntax=='cii' else {'BR-15','BR-46','BR-49'}):
    cases[-1]['expectedStage']='xsd'
  gaps.append({'id':rid,'status':'pair_materialized_unverified','sourceSha256':source_hash,'contextSha256':sha(context.encode())})
 (dest/'manifest.json').write_text(json.dumps({'profile':profile,'cases':cases},indent=2)+'\n')
 (Path('docs/validation/inventories')/(profile+'-direct-presence-gaps.json')).write_text(json.dumps({'profile':profile,'rules':gaps},indent=2)+'\n')
