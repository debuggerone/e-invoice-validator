#!/usr/bin/env python3
"""Materialize structurally aligned VEFA cases in unverified full-document seeds.

Data extraction only; does not execute schemas, rules, a build or a test.
"""
from inventory_metadata import publish, load, compact
import collections,copy,hashlib,json,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
rootdir=Path('tests/Conformance/generated')
profiles=[('en16931-ubl-invoice','tests/Conformance/generated/en16931-ubl-invoice/baseline.xml','Invoice-unit-UBL'),('en16931-ubl-creditnote','tests/Conformance/generated/en16931-ubl-creditnote/baseline.xml','CreditNote-unit-UBL'),('en16931-cii','tests/fixtures/en16931-cii/reference-candidate.xml','cii')]
ns={'v':'http://difi.no/xsd/vefa/validator/1.0'}

def flatten(node,path=()):
 path=path+(node.tag,); out=[(path,node)]
 for child in node:out.extend(flatten(child,path))
 return out

def projection(node,seed):
 nodes=flatten(node);paths=[p for p,n in nodes]
 if len(paths)!=len(set(paths)):return None,'fragment repeats an element path; no unique seed mapping'
 seed_map=collections.defaultdict(list)
 for p,n in flatten(seed):seed_map[p].append(n)
 result=[]
 for path,n in nodes:
  found=seed_map[path]
  if len(found)!=1:return None,('no corresponding seed path' if not found else 'multiple corresponding seed nodes')+': '+ '/'.join(path)
  target=found[0]
  missing=set(n.attrib)-set(target.attrib)
  if missing:return None,'seed lacks source attributes '+','.join(sorted(missing))+' at '+ '/'.join(path)
  if len(n) and (n.text or '').strip():return None,'mixed content requires manual adaptation: '+ '/'.join(path)
  if not len(n):result.append((path,n.text or '',dict(n.attrib)))
 return result,None

def signature(node):
 return tuple((p,tuple(sorted(n.attrib))) for p,n in flatten(node))

with zipfile.ZipFile('var/upstream/cen/source.zip') as archive:
 archive_root=archive.namelist()[0]
 for profile,seed_path,folder in profiles:
  seed_data=Path(seed_path).read_bytes(); seed=ET.fromstring(seed_data); dest=rootdir/profile/'vefa-adapted'; manifest_path=dest/'manifest.json';manifest=json.loads(manifest_path.read_text()); initial=[x for x in manifest['cases'] if not x.get('generatedByLeafProjection')]; registry=json.loads(Path('docs/validation/inventories',profile+'-1.3.17.json').read_text()); severities={a['id']:('warning' if a['severity']=='warning' else 'error') for a in registry['assertions'] if a.get('id')}; records=[]; valid=[]
  prefix=archive_root+'test/'+folder+'/'
  for name in sorted(archive.namelist()):
   if not name.startswith(prefix) or not name.endswith('.xml'):continue
   data=archive.read(name); tree=ET.fromstring(data)
   for ordinal,test in enumerate(tree.findall('v:test',ns),1):
    exp=[(n.tag.rsplit('}',1)[-1],(n.text or '').strip()) for a in test.findall('v:assert',ns) for n in a if n.tag.rsplit('}',1)[-1] in ('success','error','warning')]
    docs=[x for x in test if x.tag!='{'+ns['v']+'}assert']
    rec={'source_path':name[len(archive_root):],'source_sha256':sha(data),'test_ordinal':ordinal,'declared_expectations':[{'outcome':x,'rule_id':y} for x,y in exp]}
    if len(exp)!=1 or exp[0][0] not in ('success','error'):rec.update(status='not_adapted',reason='requires exactly one success or error expectation');records.append(rec);continue
    outcome,rule=exp[0]
    if rule not in severities:rec.update(status='not_adapted',reason='declared rule ID not present in the selected source assertion inventory');records.append(rec);continue
    if len(docs)!=1 or docs[0].tag!=seed.tag:rec.update(status='not_adapted',reason='fragment does not contain exactly one matching document root');records.append(rec);continue
    values,reason=projection(docs[0],seed)
    if reason:rec.update(status='not_adapted',reason=reason);records.append(rec);continue
    if not values:rec.update(status='not_adapted',reason='fragment has no uniquely mapped leaf values to project');records.append(rec);continue
    rec.update(status='pending_pair',rule_id=rule,outcome=outcome);records.append(rec);valid.append((rec,signature(docs[0]),values))
  paired=collections.defaultdict(set)
  for r,sig,values in valid:paired[(r['rule_id'],sig)].add(r['outcome'])
  cases=initial[:]
  for rec,sig,values in valid:
   if paired[(rec['rule_id'],sig)]!={'success','error'}:
    rec.update(status='not_adapted',reason='no opposite outcome with the same fragment structure and attribute names maps to the seed');continue
   doc=copy.deepcopy(seed);mapping={p:n for p,n in flatten(doc)}
   for path,value,attrs in values:
    target=mapping[path];target.text=value
    for key,val in attrs.items():target.set(key,val)
   if profile.startswith('en16931-ubl-') and rec['outcome']=='error' and rec['rule_id']=='BR-48':
    # The source fragment omits Percent; leaf projection alone would retain
    # the seed's positive percentage and reverse the declared expectation.
    cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}';cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
    category=doc.find(cac+'TaxTotal/'+cac+'TaxSubtotal/'+cac+'TaxCategory');percent=category.find(cbc+'Percent')
    if percent is not None:category.remove(percent)
   if profile.startswith('en16931-ubl-') and rec['outcome']=='error' and rec['rule_id']=='BR-IC-11':
    # The source empty date expresses absence; an empty xs:date cannot pass
    # UBL XSD. Remove the optional date and period so the same condition is
    # expressed in a complete schema-compatible document.
    cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}';cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
    delivery=doc.find(cac+'Delivery');date=delivery.find(cbc+'ActualDeliveryDate') if delivery is not None else None
    if date is not None:delivery.remove(date)
    period=doc.find(cac+'InvoicePeriod')
    if period is not None:doc.remove(period)
   payload=ET.tostring(doc,encoding='utf-8',xml_declaration=True)
   identity=sha((rec['source_path']+'#'+str(rec['test_ordinal'])).encode())[:16];filename=rec['rule_id']+'-'+rec['outcome']+'-'+identity+'.xml';(dest/filename).write_bytes(payload)
   cases.append({'path':filename,'sha256':sha(payload),'expectedRule':rec['rule_id'],'expectedRuleOutcome':rec['outcome'],'expectedSeverity':severities[rec['rule_id']] if rec['outcome']=='error' else None,'expectedDocumentValidity':None,'verified':False,'upstreamSourcePath':rec['source_path'],'upstreamSourceSha256':rec['source_sha256'],'upstreamTestOrdinal':rec['test_ordinal'],'seed':seed_path,'seedSha256':sha(seed_data),'generatedByLeafProjection':True,'adaptation':'Source fragment leaf values and attributes were projected onto unique matching seed paths. '+(('The omitted percentage was removed. ' if rec['rule_id']=='BR-48' else 'The empty date and invoice period were removed. ') if profile.startswith('en16931-ubl-') and rec['outcome']=='error' and rec['rule_id'] in ('BR-48','BR-IC-11') else '')+'Baseline validity, full rule context, schema validity, interactions and declared outcome require CI replay.'})
   rec.update(status='materialized',candidate=str(dest/filename),candidate_sha256=sha(payload))
  for c in cases:
   if c['expectedRuleOutcome']=='error' and c.get('expectedSeverity')=='fatal':c['expectedSeverity']='error'
  manifest['cases']=cases;manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
  report={'profile':profile,'source_commit':'d0dea7300c2ad60d50af4a4f31e122fdbf7c0ed3','policy':'Project only unique matching element paths with the same fragment structure for both declared outcomes; all other source cases remain explicit. Source declarations and generated full documents are unverified.','cases':records}
  publish(Path('docs/validation/inventories',profile+'-vefa-adaptation-gaps.json'),report)
