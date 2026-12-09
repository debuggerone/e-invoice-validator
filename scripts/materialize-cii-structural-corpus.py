#!/usr/bin/env python3
"""Materialize synthetic CII prohibition candidates using pinned XSD sequences.

Only simple not(child/path) assertions with a simple selected context are
constructed. Unsupported or ambiguous context/type structures remain explicit.
No schema validation or rule execution occurs in this generator.
"""
import collections,copy,hashlib,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();X='{http://www.w3.org/2001/XMLSchema}';S='{http://purl.oclc.org/dsdl/schematron}'
NS={'rsm':'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100','ram':'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100','udt':'urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100','qdt':'urn:un:unece:uncefact:data:standard:QualifiedDataType:100','xs':'http://www.w3.org/2001/XMLSchema','xsd':'http://www.w3.org/2001/XMLSchema'}
def expand(name,default=None):
 if ':' in name:
  prefix,local=name.split(':',1)
  if prefix not in NS:raise ValueError('unsupported XSD namespace')
  return '{'+NS[prefix]+'}'+local
 return '{'+default+'}'+name if default else name

class Model:
 def __init__(self,assets):
  self.types={};self.roots={};self.asset_hashes=[];self.routes={}
  for name,data in assets:
   root=ET.fromstring(data);namespace=root.get('targetNamespace');self.asset_hashes.append({'path':name,'sha256':sha(data)})
   if not namespace:continue
   for e in root.findall(X+'element'):
    if e.get('name') and e.get('type'):
     try:self.roots['{'+namespace+'}'+e.get('name')]=expand(e.get('type'),namespace)
     except ValueError:pass
   for t in root.findall(X+'complexType'):
    if not t.get('name'):continue
    key='{'+namespace+'}'+t.get('name');simple=t.find(X+'simpleContent/'+X+'extension');seq=t.find(X+'sequence')
    if seq is None:seq=t.find(X+'complexContent/'+X+'extension/'+X+'sequence')
    if simple is not None:
     try:base=expand(simple.get('base','xs:string'),namespace)
     except ValueError:base='{'+NS['xs']+'}string'
     attrs=[x.get('name') for x in simple.findall(X+'attribute') if x.get('use')=='required' and x.get('name')]
     self.types[key]={'kind':'simple','base':base,'required_attrs':attrs};continue
    if seq is None:
     if key.endswith('}DateTimeType'):self.types[key]={'kind':'datechoice'}
     elif key.endswith('}IndicatorType'):self.types[key]={'kind':'indicatorchoice'}
     else:self.types[key]={'kind':'unsupported'}
     continue
    members=[];unsupported=False
    for e in seq:
     if e.tag==X+'annotation':continue
     if e.tag!=X+'element':
      if e.get('minOccurs','1')!='0':unsupported=True
      continue
     try:
      tag=expand(e.get('ref'),namespace) if e.get('ref') else '{'+namespace+'}'+e.get('name')
      typ=expand(e.get('type'),namespace) if e.get('type') else None
     except (ValueError,TypeError):
      if e.get('minOccurs','1')!='0':unsupported=True
      continue
     members.append({'tag':tag,'type':typ,'min':int(e.get('minOccurs','1')),'max':e.get('maxOccurs','1')})
    self.types[key]={'kind':'sequence','members':members,'unsupported_required':unsupported}
 def info(self,typ):
  if typ and typ.startswith('{'+NS['xs']+'}'):return {'kind':'builtin','base':typ}
  if typ not in self.types:raise ValueError('schema type missing for selected path')
  return self.types[typ]
 def member(self,typ,tag):
  info=self.info(typ)
  if info['kind']!='sequence':raise ValueError('selected context is not an XSD sequence')
  found=[m for m in info['members'] if m['tag']==tag]
  if len(found)!=1:raise ValueError('target element absent or ambiguous in selected profile XSD')
  if found[0]['type'] is None:raise ValueError('target element has anonymous XSD type')
  return found[0]
 def assign(self,node,typ,result):
  result[id(node)]=typ
  try:info=self.info(typ)
  except ValueError:return
  if info['kind']!='sequence':return
  for child in node:
   try:m=self.member(typ,child.tag)
   except ValueError:continue
   self.assign(child,m['type'],result)
 def insert(self,parent,parent_type,tag):
  info=self.info(parent_type)
  if info['kind']!='sequence' or info.get('unsupported_required'):raise ValueError('unsupported required XSD structure')
  member=self.member(parent_type,tag);order={m['tag']:i for i,m in enumerate(info['members'])}
  if any(c.tag not in order for c in parent):raise ValueError('existing sibling not represented in XSD sequence')
  if member['max']=='1' and parent.find(tag) is not None:raise ValueError('maximum XSD occurrence already occupied')
  node=ET.Element(tag);rank=order[tag];index=next((i for i,c in enumerate(list(parent)) if order[c.tag]>rank),len(parent));parent.insert(index,node);return node,member['type']
 def fill(self,node,typ,stack=()):
  if len(stack)>9 or typ in stack:raise ValueError('recursive XSD required-content structure')
  info=self.info(typ);kind=info['kind'];local=node.tag.rsplit('}',1)[-1]
  if kind in ('simple','builtin'):
   base=info.get('base','').lower()
   if 'boolean' in base:node.text='false'
   elif any(x in base for x in ('decimal','integer','double','float')):node.text='0'
   elif 'date' in base:node.text='2026-01-01'
   else:node.text='SYNTHETIC'
   for attr in info.get('required_attrs',[]):node.set(attr,{'format':'102','currencyID':'EUR','unitCode':'C62'}.get(attr,'SYNTHETIC'))
  elif kind=='datechoice':
   child=ET.SubElement(node,'{'+NS['udt']+'}DateTimeString',{'format':'102'});child.text='20260101'
  elif kind=='indicatorchoice':ET.SubElement(node,'{'+NS['udt']+'}Indicator').text='false'
  elif kind=='sequence':
   if info.get('unsupported_required'):raise ValueError('required choice not supported')
   for m in info['members']:
    for _ in range(m['min']):
     child,child_type=self.insert(node,typ,m['tag']);self.fill(child,child_type,stack+(typ,))
  else:raise ValueError('XSD content type requires manual construction')
 def complete(self,node,typ,stack=()):
  if len(stack)>9 or typ in stack:raise ValueError('recursive XSD completion')
  info=self.info(typ)
  if info['kind']!='sequence':return
  if info.get('unsupported_required'):raise ValueError('required choice not supported')
  for m in info['members']:
   existing=node.findall(m['tag'])
   for _ in range(max(0,m['min']-len(existing))):
    child,child_type=self.insert(node,typ,m['tag']);self.fill(child,child_type,stack+(typ,))
  for child in node:
   try:m=self.member(typ,child.tag)
   except ValueError:continue
   self.complete(child,m['type'],stack+(typ,))
 def route(self,context):
  if context in self.routes:return self.routes[context]
  root_tag='{'+NS['rsm']+'}CrossIndustryInvoice';root_type=self.roots[root_tag];queue=collections.deque([(root_type,(),(root_type,))]);solutions=[];shortest=None
  while queue:
   typ,path,visited=queue.popleft()
   if shortest is not None and len(path)>shortest:break
   if len(path)>11:continue
   if len(path)>=len(context) and path[-len(context):]==context:
    shortest=len(path);solutions.append(path)
    if len(solutions)>1:break
    continue
   try:info=self.info(typ)
   except ValueError:continue
   if info['kind']!='sequence' or info.get('unsupported_required'):continue
   for m in info['members']:
    if not m['type'] or m['type'] in visited:continue
    queue.append((m['type'],path+(m['tag'],),visited+(m['type'],)))
  if len(solutions)!=1:raise ValueError('context has no unique shortest XSD route')
  self.routes[context]=solutions[0];return solutions[0]
 def ensure(self,root,steps):
  typ=self.roots[root.tag];node=root
  for tag in steps:
   member=self.member(typ,tag);existing=node.findall(tag)
   if existing:node=existing[0];typ=member['type']
   else:node,typ=self.insert(node,typ,tag)
  self.complete(root,self.roots[root.tag]);return node
 def locate(self,root,steps,descendant):
  if descendant:
   matches=root.findall('.//'+('/'.join(steps)))
  else:
   rest=steps[1:] if steps and steps[0]==root.tag else steps
   matches=[root] if not rest else root.findall('./'+('/'.join(rest)))
  return matches
 def type_for(self,root,node):
  result={};self.assign(root,self.roots[root.tag],result)
  if id(node) not in result:raise ValueError('context type cannot be mapped in selected XSD')
  return result[id(node)]

q=r'(?:ram|rsm|udt):[\w.-]+';ctx_re=re.compile(r'^(/|//)?('+q+r'(?:/'+q+r')*)$');pred_re=re.compile(r'^not\(('+q+r'(?:/'+q+r')*)\)$')
def source_rules(data):
 rows=[]
 for rule in ET.fromstring(data).iter(S+'rule'):
  for node in rule.findall(S+'assert'):
   rid=node.get('id')
   if rid:rows.append({'id':rid,'context':rule.get('context',''),'test':node.get('test',''),'severity':node.get('flag') or node.get('role') or 'fatal'})
 return rows

def schema_for(profile):
 if profile.startswith('zugferd-'):
  label=profile.removeprefix('zugferd-');inventory=json.loads(Path(f'docs/validation/inventories/zugferd-{label}-2.5.2.json').read_text());assets=[]
  for a in inventory['assets']:
   if not a['path'].endswith('.xsd'):continue
   data=(Path('var/upstream/zugferd/original-package')/a['path']).read_bytes()
   if sha(data)!=a['sha256']:raise ValueError('FeRD XSD hash mismatch')
   assets.append((a['path'],data))
  return Model(assets)
 package=Path('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip');assets=[]
 with zipfile.ZipFile(package) as z:
  for n in z.namelist():
   if n.startswith('resources/cii/16b/xsd/') and n.endswith('.xsd'):assets.append((n,z.read(n)))
 return Model(assets)

def source_for(profile):
 if profile.startswith('zugferd-'):
  labels={'basic-wl':(1,'BASICWL','BASIC-WL'),'basic':(2,'BASIC','BASIC'),'comfort':(3,'EN16931','EN16931'),'extended':(4,'EXTENDED','EXTENDED')};i,folder,label=labels[profile.removeprefix('zugferd-')];name=f'Schema/{i}_Factur-X_1.09.2_{folder}/FACTUR-X_{label}.sch'
  with zipfile.ZipFile('var/ZUGFeRD_2.5.2_DE.zip') as z:return name,z.read(name)
 version='1.3.16' if profile.startswith('xrechnung-') else '1.3.17';name='schematron/preprocessed/EN16931-CII-validation-preprocessed.sch'
 with zipfile.ZipFile(f'var/upstream/cen/en16931-cii-{version}.zip') as z:return name,z.read(name)

def main():
 scenarios=[{'folder':'en16931-cii','profile':'en16931-cii','identity':'urn:cen.eu:en16931:2017'}]
 for name,identity in [('basic-wl','urn:factur-x.eu:1p0:basicwl'),('basic','urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic'),('comfort','urn:cen.eu:en16931:2017'),('extended','urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended')]:scenarios.append({'folder':'zugferd-'+name,'profile':'zugferd-'+name,'identity':identity})
 for s in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
  if s['syntax']!='cii':continue
  folder=re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-');scenarios.append({'folder':folder,'profile':'xrechnung-cii','identity':s['document_identifiers'][0],'overrides':{x['rule_id']:x['level'] for x in s['severity_overrides']}})
 xml_dir=Path('tests/Conformance/generated/cii-shared-rule-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[];models={}
 for scenario in scenarios:
  profile=scenario['profile'];folder=scenario['folder'];model=models.setdefault(profile,schema_for(profile));source_path,data=source_for(profile);grouped=collections.defaultdict(list)
  for row in source_rules(data):grouped[row['id']].append(row)
  if profile=='en16931-cii':seed_path=Path('tests/fixtures/en16931-cii/reference-candidate.xml')
  elif profile=='xrechnung-cii':seed_path=Path('tests/Conformance/generated/xrechnung-cii/baseline.xml')
  else:seed_path=Path('tests/Conformance/generated')/profile/'positive.xml'
  seed=ET.fromstring(seed_path.read_bytes());identity=seed.find('./{'+NS['rsm']+'}ExchangedDocumentContext/{'+NS['ram']+'}GuidelineSpecifiedDocumentContextParameter/{'+NS['ram']+'}ID');identity.text=scenario['identity'];results_rules=[]
  for rid,options in sorted(grouped.items()):
   selected=None;reasons=[]
   for row in options:
    text=row['context'].strip();cm=ctx_re.fullmatch(text);wild=re.fullmatch(r"//ram:\*\[ends-with\(name\(\),\s*'([^']+)'\)\]",text);pm=pred_re.fullmatch(row['test'].strip())
    if not (cm or wild) or not pm:reasons.append('context or absence predicate requires unsupported XPath semantics');continue
    context=tuple(expand(s) for s in cm.group(2).split('/')) if cm else ();target=tuple(expand(s) for s in pm.group(1).split('/'));descendant=bool(cm and cm.group(1)=='//')
    def locate(document):
     if not wild:return model.locate(document,context,descendant)
     suffix=wild.group(1);return [n for n in document.iter() if n.tag.startswith('{'+NS['ram']+'}') and n.tag.rsplit('}',1)[-1].endswith(suffix)]
    try:
     positive=copy.deepcopy(seed);matches=locate(positive)
     if not matches:
      if wild:
       name={'ReferencedDocument':'AdditionalReferencedDocument','TradeTax':'ApplicableTradeTax'}.get(wild.group(1))
       if not name:raise ValueError('wildcard context has no supported synthetic anchor')
       if wild.group(1)=='ReferencedDocument':
        route=('{'+NS['rsm']+'}SupplyChainTradeTransaction','{'+NS['ram']+'}ApplicableHeaderTradeAgreement','{'+NS['ram']+'}AdditionalReferencedDocument')
       else:route=model.route(('{'+NS['ram']+'}'+name,))
      else:route=model.route(context) if descendant else (context[1:] if context and context[0]==positive.tag else context)
      model.ensure(positive,route);matches=locate(positive)
     if not matches:raise ValueError('context could not be activated in synthetic seed')
     if any(n.findall('./'+'/'.join(target)) for n in matches):raise ValueError('prohibited target already occurs in a positive context')
     active=matches[0];active_type=model.type_for(positive,active);negative=copy.deepcopy(positive);negative_matches=locate(negative);node=negative_matches[0];typ=active_type
     for tag in target:
      member=model.member(typ,tag);existing=node.findall(tag)
      if existing:node=existing[0];typ=member['type']
      else:node,typ=model.insert(node,typ,tag)
     model.fill(node,typ);model.complete(negative,model.roots[negative.tag])
     p=ET.tostring(positive,encoding='utf-8',xml_declaration=True);n=ET.tostring(negative,encoding='utf-8',xml_declaration=True)
     selected=(row,p,n);break
    except (ValueError,KeyError,AttributeError,TypeError) as error:reasons.append(str(error))
   if selected is None:results_rules.append({'id':rid,'status':'not_materialized','reasons':sorted(set(reasons))});continue
   row,p,n=selected;ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);severity=scenario.get('overrides',{}).get(rid,'warning' if row['severity']=='warning' else 'error').replace('fatal','error')
   results_rules.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(data),'context_sha256':sha(row['context'].encode()),'predicate_sha256':sha(row['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity},'qualification':'Synthetic full-document candidate with source context activated and XSD-order insertion; schema validity, interactions and outcomes require #81 replay.'})
  results.append({'profile':folder,'inventory_profile':profile,'document_identifier':scenario['identity'],'schema_assets':model.asset_hashes,'rules':results_rules})
 Path('docs/validation/inventories/cii-structural-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')

if __name__=='__main__':main()
