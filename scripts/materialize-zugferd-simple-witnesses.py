#!/usr/bin/env python3
"""Capture elementary presence-rule pairs using hash-matched FeRD XSLT and local seeds.

Does not execute schemas or validation rules. XML candidates are unverified.
"""
from inventory_metadata import publish, load, compact
import collections,copy,hashlib,json,re
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
ns={'ram':'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100','rsm':'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100','udt':'urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100'}
xsl='{http://www.w3.org/1999/XSL/Transform}';svrl='{http://purl.oclc.org/dsdl/svrl}'
pat=re.compile(r'^\(?\s*((?:ram|rsm|udt):[\w.-]+(?:/(?:ram|rsm|udt):[\w.-]+)*)\s*\)?$');ctxpat=re.compile(r'^//(?:ram|rsm|udt):[\w.-]+(?:/(?:ram|rsm|udt):[\w.-]+)*$')
for profile,label in [('zugferd-basic-wl','basic-wl'),('zugferd-basic','basic'),('zugferd-comfort','comfort'),('zugferd-extended','extended')]:
 invpath=Path('docs/validation/inventories')/f'zugferd-{label}-2.5.2.json';inv=json.loads(invpath.read_text());artifact=next(x for x in inv['assets'] if x['key'].endswith('-4'));source_path=Path('var/upstream/zugferd/landrix')/artifact['path'];data=source_path.read_bytes()
 if sha(data)!=artifact['sha256']:raise ValueError('FeRD XSLT hash mismatch')
 seed_path=Path('tests/Conformance/generated')/profile/'positive.xml';seed_data=seed_path.read_bytes();seed=ET.fromstring(seed_data); dest=seed_path.parent/'rule-presence';dest.mkdir(parents=True,exist_ok=True);rules=collections.defaultdict(list)
 for template in ET.fromstring(data).iter(xsl+'template'):
  context=template.get('match','')
  for node in template.iter(svrl+'failed-assert'):
   idnode=next((x for x in node.findall(xsl+'attribute') if x.get('name')=='id'),None)
   if idnode is None:continue
   rid=''.join(idnode.itertext()).strip(); flag=next((x for x in node.findall(xsl+'attribute') if x.get('name')=='flag'),None);severity='warning' if flag is not None and ''.join(flag.itertext()).strip()=='warning' else 'error'
   rules[rid].append((context,node.get('test',''),severity))
 cases=[];gaps=[]
 for rid,assertions in sorted(rules.items()):
  selected=None;reasons=[]
  for context,test,severity in assertions:
   match=pat.fullmatch(test.strip())
   if not match:reasons.append('assertion is not a simple relative element-presence predicate');continue
   if not ctxpat.fullmatch(context):reasons.append('rule context is not a simple descendant path');continue
   matches=seed.findall('.'+context,ns)
   if len(matches)!=1:reasons.append('seed has '+str(len(matches))+' matching rule-context nodes');continue
   children=matches[0].findall(match.group(1),ns)
   if len(children)!=1:reasons.append('seed has '+str(len(children))+' matching predicate element nodes');continue
   selected=(context,match.group(1),severity);break
  if selected is None:
   gaps.append({'id':rid,'status':'not_materialized','reasons':sorted(set(reasons))});continue
  context,child,severity=selected
  for outcome in ('success','error'):
   doc=copy.deepcopy(seed)
   if outcome=='error':
    context_node=doc.findall('.'+context,ns)[0];child_parent,_,child_name=child.rpartition('/');parent=context_node.find(child_parent,ns) if child_parent else context_node;parent.remove(parent.findall(child_name,ns)[0])
   payload=ET.tostring(doc,encoding='utf-8',xml_declaration=True);filename=rid+'-'+outcome+'.xml';(dest/filename).write_bytes(payload)
   cases.append({'path':filename,'sha256':sha(payload),'expectedRule':rid,'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome=='error' else None,'sourceXslPath':artifact['path'],'sourceXslSha256':artifact['sha256'],'sourceContext':context,'presenceChild':child,'seedPath':str(seed_path),'seedSha256':sha(seed_data),'verified':False,'qualification':'Static presence-predicate adaptation; seed profile/XSD validity, context firing, severity and overlapping failures require CI replay. Removing the element may fail XSD before Schematron.'})
   if rid=='BR-CO-18' and outcome=='error':cases[-1]['expectedStage']='xsd'
  gaps.append({'id':rid,'status':'pair_materialized_unverified','sourceContext':context,'presenceChild':child})
 (dest/'manifest.json').write_text(json.dumps(compact({'profile':profile,'version':'2.5.2','cases':cases}),indent=2)+'\n')
 publish(Path('docs/validation/inventories')/f'{profile}-presence-adaptation-gaps.json',{'profile':profile,'sourceInventory':str(invpath),'rules':gaps})
