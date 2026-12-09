#!/usr/bin/env python3
"""Create synthetic CII count-rule candidates with XSD-aware occurrence bounds.

Does not execute schemas, rules, tests or a validator.
"""
import collections,copy,hashlib,importlib.util,json,re
from pathlib import Path
from xml.etree import ElementTree as ET
spec=importlib.util.spec_from_file_location('cii_structural',Path('scripts/materialize-cii-structural-corpus.py'));base=importlib.util.module_from_spec(spec);spec.loader.exec_module(base)
sha=lambda x:hashlib.sha256(x).hexdigest();q=r'(?:ram|rsm|udt):[\w.-]+';predicate=re.compile(r'^\(?\s*count\(\s*('+q+r'(?:/'+q+r')*)\s*\)\s*(<=|=)\s*1\s*\)?$')
scenarios=[{'folder':'en16931-cii','profile':'en16931-cii','identity':'urn:cen.eu:en16931:2017'}]
for name,identity in [('basic-wl','urn:factur-x.eu:1p0:basicwl'),('basic','urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic'),('comfort','urn:cen.eu:en16931:2017'),('extended','urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended')]:scenarios.append({'folder':'zugferd-'+name,'profile':'zugferd-'+name,'identity':identity})
for s in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
 if s['syntax']=='cii':scenarios.append({'folder':re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-'),'profile':'xrechnung-cii','identity':s['document_identifiers'][0],'overrides':{x['rule_id']:x['level'] for x in s['severity_overrides']}})
xml_dir=Path('tests/Conformance/generated/cii-cardinality-rule-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[]
for scenario in scenarios:
 profile=scenario['profile'];model=base.schema_for(profile);source_path,source_data=base.source_for(profile);grouped=collections.defaultdict(list)
 for row in base.source_rules(source_data):grouped[row['id']].append(row)
 seed_path=Path('tests/fixtures/en16931-cii/reference-candidate.xml') if profile=='en16931-cii' else Path('tests/Conformance/generated')/profile/('baseline.xml' if profile=='xrechnung-cii' else 'positive.xml')
 seed=ET.fromstring(seed_path.read_bytes());seed.find('./{'+base.NS['rsm']+'}ExchangedDocumentContext/{'+base.NS['ram']+'}GuidelineSpecifiedDocumentContextParameter/{'+base.NS['ram']+'}ID').text=scenario['identity'];rows=[]
 for rid,options in sorted(grouped.items()):
  chosen=None;reasons=[]
  for row in options:
   cm=base.ctx_re.fullmatch(row['context'].strip());pm=predicate.fullmatch(row['test'].strip())
   if not cm or not pm:reasons.append('not a simple selected-context count(path) <= 1 or = 1 assertion');continue
   context=tuple(base.expand(s) for s in cm.group(2).split('/'));target=tuple(base.expand(s) for s in pm.group(1).split('/'));descendant=cm.group(1)=='//';operator=pm.group(2)
   try:
    positive=copy.deepcopy(seed);matches=model.locate(positive,context,descendant)
    if not matches:
     route=model.route(context) if descendant else (context[1:] if context and context[0]==positive.tag else context);model.ensure(positive,route);matches=model.locate(positive,context,descendant)
    if len(matches)!=1:raise ValueError('positive seed does not have exactly one selected context')
    node=matches[0];typ=model.type_for(positive,node)
    for tag in target[:-1]:
     m=model.member(typ,tag);existing=node.findall(tag)
     if len(existing)>1:raise ValueError('intermediate target path is ambiguous')
     if existing:node=existing[0];typ=m['type']
     else:node,typ=model.insert(node,typ,tag)
    member=model.member(typ,target[-1]);present=node.findall(target[-1])
    if len(present)>1:raise ValueError('positive seed already has more than one selected target')
    if not present:
     new,new_type=model.insert(node,typ,target[-1]);model.fill(new,new_type)
    if rid=='CII-SR-003':
     process=node.find(target[-1]);identifier=process.find(base.expand('ram:ID'))
     if identifier is None:identifier=ET.SubElement(process,base.expand('ram:ID'))
     identifier.text='urn:example:process'
    model.complete(positive,model.roots[positive.tag]);matches=model.locate(positive,context,descendant)
    if len(matches)!=1 or len(matches[0].findall('./'+'/'.join(target)))!=1:raise ValueError('positive target count is not exactly one')
    negative=copy.deepcopy(positive);node=model.locate(negative,context,descendant)[0];typ=model.type_for(negative,node)
    for tag in target[:-1]:m=model.member(typ,tag);node=node.findall(tag)[0];typ=m['type']
    member=model.member(typ,target[-1]);existing=node.findall(target[-1]);max_count=member['max']
    if operator=='=' and member['min']==0:node.remove(existing[0])
    elif max_count=='unbounded' or int(max_count)>1:
     placeholder,_=model.insert(node,typ,target[-1]);idx=list(node).index(placeholder);node.remove(placeholder);node.insert(idx,copy.deepcopy(existing[0]))
    else:raise ValueError('profile XSD does not permit the count-changing negative mutation')
    chosen=(row,ET.tostring(positive,encoding='utf-8',xml_declaration=True),ET.tostring(negative,encoding='utf-8',xml_declaration=True));break
   except (ValueError,KeyError,AttributeError,TypeError,IndexError) as error:reasons.append(str(error))
  if chosen is None:rows.append({'id':rid,'status':'not_materialized','reasons':sorted(set(reasons))});continue
  row,pos,neg=chosen;ph=sha(pos);nh=sha(neg);(xml_dir/(ph+'.xml')).write_bytes(pos);(xml_dir/(nh+'.xml')).write_bytes(neg);severity=scenario.get('overrides',{}).get(rid,'warning' if row['severity']=='warning' else 'error').replace('fatal','error')
  negative={'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity}
  if rid in ('CII-SR-003','CII-SR-009','CII-SR-010'):negative['expected_stage']='profile'
  rows.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(source_data),'context_sha256':sha(row['context'].encode()),'predicate_sha256':sha(row['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':negative,'qualification':'Synthetic full-document count-rule candidates using schema occurrence metadata; actual schema validity and rule outcomes require #81 replay.'})
 results.append({'profile':scenario['folder'],'inventory_profile':profile,'document_identifier':scenario['identity'],'schema_assets':model.asset_hashes,'rules':rows})
Path('docs/validation/inventories/cii-cardinality-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')
