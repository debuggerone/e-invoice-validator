#!/usr/bin/env python3
"""Package native synthetic-seed observations and a per-profile per-ID gap register.

This consumes CI discovery output only. It never treats a baseline without an
observed diagnostic as proof that the positive rule context fired.
"""
import argparse,hashlib,json,shutil
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest()
p=argparse.ArgumentParser();p.add_argument('--seeds',type=Path,required=True);p.add_argument('--results',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args()
selection=json.loads((a.seeds/'selection.json').read_text());a.output.mkdir(parents=True,exist_ok=True);summary=[]
for profile in selection['profiles']:
 folder=profile['folder'];group=a.results/folder;inventory=json.loads(Path(profile['inventory_file']).read_text());out=a.output/folder;out.mkdir();allowed={x['sha256'] for x in profile['seeds']};manifest_path=group/'manifest.json'
 data=json.loads(manifest_path.read_text()) if manifest_path.exists() else None
 if data is not None and data.get('status')!='native-discovery-candidates':raise ValueError('Unexpected discovery status')
 by_rule={};pairs=[];unmapped=[]
 for candidate in data.get('cases',[]) if data else []:
  positive=candidate.get('positivePath');negative=candidate.get('path');pos_hash=candidate.get('positiveSha256');neg_hash=candidate.get('xmlSha256')
  if not positive or not negative or Path(positive).name!=positive or Path(negative).name!=negative:raise ValueError('Unsafe discovery pair path')
  if pos_hash not in allowed:raise ValueError('Discovery baseline is not an approved staged seed')
  pos=(group/positive).read_bytes();neg=(group/negative).read_bytes()
  if sha(pos)!=pos_hash or sha(neg)!=neg_hash:raise ValueError('Discovery pair checksum mismatch')
  for diagnostic in candidate.get('diagnostics',[]):
   rid=diagnostic.get('rule')
   if not rid:continue
   pos_name='positive-'+pos_hash+'.xml';neg_name='negative-'+neg_hash+'.xml'
   if not (out/pos_name).exists():(out/pos_name).write_bytes(pos)
   if not (out/neg_name).exists():(out/neg_name).write_bytes(neg)
   pair={'rule_id':rid,'positive':pos_name,'positive_sha256':pos_hash,'positive_expected':'target diagnostic absent; firing not established','negative':neg_name,'negative_sha256':neg_hash,'negative_expected':'target diagnostic observed','negative_expected_valid':candidate.get('expectedValid'),'severity':diagnostic['severity'],'source':diagnostic['source'],'source_sha256':diagnostic['sha256'],'stylesheet_index':diagnostic['stylesheetIndex'],'provenance':'redistributable repository fixture; deterministic native mutation; independent reference replay outstanding'}
   by_rule.setdefault(rid,[]).append(pair);pairs.append(pair)
 known={r['id'] for r in inventory['rules']};rows=[]
 for rule in inventory['rules']:
  rid=rule['id'];witness=by_rule.get(rid,[])
  if witness:status='pair_candidate';reason='positive baseline lacks the target diagnostic; positive context firing and reference parity are not established'
  elif data is None:status='gap';reason='discovery output missing; runner may not have completed'
  elif data.get('skippedCoveredTargets'):status='static_coverage';reason='The assembled static corpus accounts for all targets in this profile.'
  elif data.get('baselineCount',0)==0:status='gap';reason='no complete valid staged synthetic baseline was available'
  elif data.get('attempts',0)>=data.get('limit',0):status='gap';reason='mutation budget exhausted or target was not observed'
  else:status='gap';reason='target was not observed in available synthetic seed mutations'
  rows.append({'id':rid,'status':status,'reason':reason,'witnesses':witness})
 for rid,items in by_rule.items():
  if rid not in known:unmapped.append({'id':rid,'witnesses':items,'reason':'observed runtime ID is absent from the source gap inventory'})
 result={'profile':folder,'inventory_profile':profile['inventory_profile'],'syntax':profile['syntax'],'document_identifier':profile['document_identifier'],'source_inventory':profile['inventory_file'],'status':'native-discovery-provisional','source_run_present':data is not None,'baselines':data.get('baselineCount',0) if data else 0,'attempts':data.get('attempts',0) if data else 0,'pairs':pairs,'rules':rows,'unmapped_observations':unmapped,'limitations':['A positive target diagnostic absence is not proof the rule context fired.','Native evidence is not independent reference parity.','Gaps are not automatically unreachable.']}
 (out/'manifest.json').write_text(json.dumps(result,indent=2)+'\n');summary.append({'profile':folder,'inventory_ids':len(rows),'pair_candidate_ids':sum(r['status']=='pair_candidate' for r in rows),'gaps':sum(r['status']=='gap' for r in rows),'manifest':str(out/'manifest.json')})
notices=a.output/'licenses';notices.mkdir(exist_ok=True)
for filename in ('LICENSE','NOTICE','tests/Conformance/THIRD-PARTY.md','tests/Conformance/licenses/LICENSE-EUPL-1.2.txt'):
 shutil.copyfile(filename,notices/Path(filename).name)
(a.output/'summary.json').write_text(json.dumps({'standard':selection['standard'],'profiles':summary},indent=2)+'\n')
