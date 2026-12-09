#!/usr/bin/env python3
"""Assemble pinned project XML candidates and native discoveries into a corpus.

This runs in CI after discovery. A candidate is not proof of rule reachability,
positive context firing, schema validity or independent reference parity.
"""
import argparse,hashlib,json,collections,shutil
from functools import lru_cache
from xrechnung_fixture_context import ci_schema, complete
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
p=argparse.ArgumentParser();p.add_argument('--seeds',type=Path,required=True);p.add_argument('--native',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--require-complete',action='store_true');p.add_argument('--write-discovery-targets',action='store_true');a=p.parse_args()
if a.output.exists():raise FileExistsError(a.output)
selection=json.loads((a.seeds/'selection.json').read_text());a.output.mkdir(parents=True);assets=a.output/'xml';assets.mkdir();profiles=[];all_missing=0
bounds_path=Path('docs/validation/inventories/ubl-sr-xsd-bounds.json')
bounds_groups={g['profile']:{proof['id']:proof for proof in g['proofs']} for g in json.loads(bounds_path.read_text())['profiles']} if bounds_path.exists() else {}
minimum_bounds=json.loads(Path('docs/validation/inventories/zugferd-minimum-xsd-exclusions.json').read_text())
bounds_groups[minimum_bounds['profile']]={proof['id']:{**proof,'reason':proof['reason']+' Pinned XSD SHA-256: '+minimum_bounds['schema_sha256']} for proof in minimum_bounds['proofs']}
shared_groups=collections.defaultdict(list)
for name in ('business-field-static-candidates.json','scenario-business-static-candidates.json','ubl-cr-static-candidates.json','ubl-sr-static-candidates.json','ubl-sr-context-static-candidates.json','peppol-national-static-candidates.json','cii-structural-static-candidates.json','cii-cardinality-static-candidates.json','cii-datatype-context-static-candidates.json','datatype-static-candidates.json','datatype-xsd-first-static-candidates.json'):
 shared_path=Path('docs/validation/inventories')/name
 if shared_path.exists():
  for group in json.loads(shared_path.read_text())['profiles']:shared_groups[group['profile']].append(group)

scenario_exclusions=json.loads(Path('docs/validation/inventories/scenario-rule-exclusions.json').read_text())

def scenario_inventory(folder, standard):
 inv=Path('docs/validation/inventories')
 if standard=='xrechnung':
  data=json.loads((inv/'xrechnung-all-scenario-rule-gaps-2026-08-31.json').read_text())
  return next(group for group in data['scenarios'] if group['folder']==folder)
 if standard=='peppol':
  data=json.loads((inv/'peppol-scenario-rule-gaps-3.0.22.json').read_text())
  return data['profiles'][folder.removeprefix('peppol-bis-billing-')]
 return None

def include(path,expected):
 path=Path(path)
 if path.is_symlink() or not path.is_file():raise ValueError('Missing or linked project candidate: '+str(path))
 data=path.read_bytes();digest=sha(data)
 if digest!=expected:raise ValueError('Candidate SHA mismatch: '+str(path))
 root=ET.fromstring(data)
 if root.tag.rsplit('}',1)[-1] not in ('Invoice','CreditNote','CrossIndustryInvoice'):raise ValueError('Not a full invoice document: '+str(path))
 dst=assets/(digest+'.xml')
 if not dst.exists():dst.write_bytes(data)
 return {'path':'xml/'+digest+'.xml','sha256':digest,'syntax_root':root.tag.rsplit('}',1)[-1]}

def eligible_static(entry,expected_root):
 path=Path(entry['path'])
 if path.is_absolute() or '..' in path.parts or not path.is_relative_to(Path('tests')):raise ValueError('Candidate outside project test corpus')
 if not path.is_file() or not entry.get('declared_sha256'):return None
 result=include(path,entry['declared_sha256'])
 if result['syntax_root']!=expected_root:return None
 result.update({'kind':'static-declaration','expected_stage':entry.get('expected_stage','schematron'),'source_sha256':entry.get('source_sha256') or entry.get('source_xsl_sha256'),'severity':entry.get('expected_severity'),'verified':False})
 return result

@lru_cache(maxsize=None)
def completed_xrechnung(digest, cvd):
 data=complete(ci_schema(),(assets/(digest+'.xml')).read_bytes(),cvd)
 completed=sha(data);path=assets/(completed+'.xml')
 if not path.exists():path.write_bytes(data)
 return {'path':'xml/'+completed+'.xml','sha256':completed,'derived_from_sha256':digest,'kind':'completed-xrechnung-context'}

for profile in selection['profiles']:
 folder=profile['folder'];gap=json.loads(Path(profile['inventory_file']).read_text());native_dir=a.native/folder;native_file=native_dir/'manifest.json';native=json.loads(native_file.read_text()) if native_file.exists() else {'rules':[],'pairs':[]};native_rules={r['id']:r for r in native['rules']}
 expected_root={'invoice':'Invoice','creditnote':'CreditNote','cii':'CrossIndustryInvoice'}[profile['syntax']]
 identity=profile['document_identifier'];runtime_rules={}
 if profile['inventory_profile'].startswith('en16931-'):
  runtime_path=Path('docs/validation/inventories')/(profile['inventory_profile']+'-source-runtime-1.3.17.json')
  runtime_rules={r['id']:r for r in json.loads(runtime_path.read_text())['rule_ids']}
 proofs={}
 if profile['inventory_profile'].startswith('zugferd-'):
  proof_path=Path('tests/Conformance/generated')/profile['inventory_profile']/'rule-supplemental/manifest.json'
  if proof_path.exists():proofs={row['id']:row for row in json.loads(proof_path.read_text())['unreachableFailures']}
 shared=shared_groups.get(folder,[]);shared_rules=collections.defaultdict(list)
 for group in shared:
  if group['document_identifier']!=identity:raise ValueError('Shared candidate profile identity mismatch: '+folder)
  for item in group['rules']:
   if item['status']=='pair_materialized_unverified':shared_rules[item['id']].append(item)
 scenario=scenario_inventory(folder,selection['standard'])
 if scenario is not None and identity not in scenario['document_identifiers']:
  raise ValueError('Scenario inventory identity mismatch: '+folder)
 rows=[]
 for rule in (scenario['rules'] if scenario is not None else gap['rules']):
  id=rule['id'];positive=[];negative=[]
  # Standard-profile static documents must never be attributed to extension/CVD.
  if scenario is not None:
   for side,bucket in (('local_positive',positive),('local_negative',negative)):
    for ref in rule[side]:
     candidate=eligible_static({'path':ref['path'],'declared_sha256':ref['sha256'],'expected_severity':ref.get('severity'),'expected_stage':ref.get('expected_stage','schematron'),'source_sha256':ref.get('source_sha256')},expected_root)
     if candidate is not None:bucket.append(candidate)
  else:
   for field,items in (('positive',rule.get('local_full_positive',[])),('negative',rule.get('local_full_negative',[]))):
    for item in items:
     candidate=eligible_static(item,expected_root)
     if candidate is not None:(positive if field=='positive' else negative).append(candidate)
  # Scenario-specific UBL candidates are bound by the exact document identity,
  # including XRechnung extension/CVD; no standard-profile seed is reused.
  for shared_pair in ([] if scenario is not None else shared_rules.get(id,[])):
   for field,items in (('positive',positive),('negative',negative)):
    ref=shared_pair[field]
    candidate=eligible_static({'path':ref['path'],'declared_sha256':ref['sha256'],'expected_severity':ref.get('severity'),'expected_stage':ref.get('expected_stage','schematron'),'source_sha256':shared_pair['source_sha256']},expected_root)
    if candidate is not None:items.append(candidate)
  for pair in native_rules.get(id,{}).get('witnesses',[]):
   posname=pair['positive'];negname=pair['negative']
   if Path(posname).name!=posname or Path(negname).name!=negname:raise ValueError('Unsafe native pair path')
   pos=include(native_dir/posname,pair['positive_sha256']);neg=include(native_dir/negname,pair['negative_sha256'])
   if pos['syntax_root']!=expected_root or neg['syntax_root']!=expected_root:raise ValueError('Native pair has wrong syntax')
   pos.update({'kind':'native-candidate','source_sha256':pair['source_sha256'],'severity':None,'verified':False});neg.update({'kind':'native-candidate','source_sha256':pair['source_sha256'],'severity':pair['severity'],'verified':False});positive.append(pos);negative.append(neg)
  if selection['standard']=='xrechnung':
   positive.extend([{**case, **completed_xrechnung(case['sha256'], '-cvd-' in folder)} for case in positive])
  positive=list({(x['sha256'],x.get('severity')):x for x in positive}.values());negative=list({(x['sha256'],x.get('severity')):x for x in negative}.values())
  reachability=rule.get('reachability',{});scope=rule.get('applicability',{})
  if id in scenario_exclusions.get(folder,{}):
   exclusion=scenario_exclusions[folder][id];status=exclusion['status'];reason=exclusion['reason']+' Pinned SHA-256: '+', '.join(exclusion['source_sha256'])
  elif scenario is not None and (rule.get('witness_status') or rule.get('pair_status'))=='not_applicable_to_syntax':
   status='not_applicable_to_syntax';reason=rule['proof']['reason']
  elif scenario is None and scope.get('status')=='root_context_excludes_profile':status='not_applicable_to_syntax';reason=scope.get('reason')
  elif id in bounds_groups.get(folder,{}):status='unreachable_by_schema';reason=bounds_groups[folder][id]['reason']
  elif id in proofs:status='unreachable_as_source_failure';reason=proofs[id]['reason']+' Pinned stylesheet: '+proofs[id]['sourceSha256']
  elif reachability.get('status')=='unreachable_as_failure_in_source' and id in runtime_rules and runtime_rules[id].get('source') and runtime_rules[id].get('runtime') and all(x.get('constant_true') for x in runtime_rules[id]['source']) and all(x.get('constant_true') for x in runtime_rules[id]['runtime']):status='unreachable_as_source_failure';reason='The pinned release source and compiled assertion both record an unconditional true predicate; a negative assertion witness is not possible for this ID.'
  elif positive and any(n.get('severity') for n in negative):status='candidate_pair';reason='Targeted complete XML candidates exist; native and independent evidence remain required.'
  else:
   status='implementation_gap';reason='Missing positive candidate' if not positive and negative else 'Missing negative candidate or declared severity' if positive else 'Missing positive and negative candidates';all_missing+=1
  rows.append({'id':id,'status':status,'reason':reason,'positive':positive,'negative':negative,'source_inventory':profile['inventory_file']})
 if a.write_discovery_targets:
  pending=[row['id'] for row in rows if row['status']=='implementation_gap']
  (a.seeds/folder/'targets.json').write_text(json.dumps(pending,indent=2)+'\n')
 profiles.append({'profile':folder,'inventory_profile':profile['inventory_profile'],'syntax':profile['syntax'],'document_identifier':identity,'native_output_present':native_file.exists(),'rules':rows})
summary={'schema_version':1,'standard':selection['standard'],'status':'candidate-corpus-unverified','profiles':profiles,'implementation_gap_count':all_missing,'limitations':['Static and native-derived pairs are candidates, not proof of positive rule-context activation.','Native mutation observations do not replace independent reference comparison.','Context-dependent rules without candidates remain implementation gaps.']}
(a.output/'manifest.json').write_text(json.dumps(summary,indent=2)+'\n')
notices=a.output/'licenses'
notices.mkdir()
for path in ('LICENSE','NOTICE','tests/Conformance/THIRD-PARTY.md','tests/Conformance/licenses/LICENSE-EUPL-1.2.txt','resources/zugferd/2.5.2/NOTICE.md'):
 shutil.copyfile(path,notices/Path(path).name)
files=sorted(p for p in a.output.rglob('*') if p.is_file());(a.output/'SHA256SUMS').write_text(''.join(f'{sha(p.read_bytes())}  {p.relative_to(a.output).as_posix()}\n' for p in files))
print('Assembled',len(profiles),'profiles with',all_missing,'implementation gaps')
if a.require_complete and all_missing:raise SystemExit('Incomplete targeted rule corpus; inspect manifest implementation gaps')
