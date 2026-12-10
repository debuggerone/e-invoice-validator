#!/usr/bin/env python3
"""Index checksum-verified discovery corpora without promoting candidates to proof."""
import argparse, hashlib, json, subprocess, sys
from collections import Counter
from pathlib import Path
STANDARDS=('en16931','xrechnung','zugferd','peppol')
STATUS={'candidate_pair':'unresolved','not_applicable_to_syntax':'not_applicable','not_applicable_to_profile':'not_applicable','unreachable_as_source_failure':'unreachable','unreachable_by_schema':'unreachable'}
def build(root, repository, run_id, commit, reference_root=None):
 profiles=[]
 for standard in STANDARDS:
  corpus=root/standard/'corpus'
  subprocess.run([sys.executable,'scripts/verify-release-rule-corpus.py',str(corpus),standard],check=True,stdout=subprocess.DEVNULL)
  manifest=json.loads((corpus/'manifest.json').read_text())
  replay=json.loads((root/standard/'corpus-replay.json').read_text())
  replay_index={}
  for item in replay['results']:
   key=(item['profile'],item['rule'])
   if key in replay_index: raise ValueError('Duplicate replay evidence: '+str(key))
   replay_index[key]=item
  for profile in manifest['profiles']:
   rules=[]
   for rule in profile['rules']:
    status=STATUS[rule['status']]
    fixtures=[]
    for expected in ('positive','negative'):
     for item in rule.get(expected,[]):
      fixtures.append({'path':item['path'],'sha256':item['sha256'],'expected':expected,'expected_stage':item.get('expected_stage'),'expected_severity':item.get('severity'),'verified':False})
    native=None
    observed=replay_index.get((profile['profile'],rule['id']))
    if status=='unresolved' and observed and observed.get('matched') is True:
     positive={f['sha256']:f for f in fixtures if f['expected']=='positive'}
     negative={f['sha256']:f for f in fixtures if f['expected']=='negative'}
     pos=next((x for x in observed.get('observations',[]) if x.get('field')=='positive' and x.get('sha256') in positive and x.get('Complete') is True and x.get('IsValid') is True and x.get('profile')==profile['document_identifier']),None)
     neg=None
     for x in observed.get('observations',[]):
      fixture=negative.get(x.get('sha256'))
      if x.get('field')!='negative' or not fixture or x.get('Complete') is not True: continue
      match=next((diag for diag in x.get('diagnostics',[]) if diag.get('Stage')=='schematron' and diag.get('Rule')==rule['id'] and diag.get('Severity')==fixture.get('expected_severity')),None)
      if match: neg=(x,match);break
     if pos and neg:
      status='verified'; positive[pos['sha256']]['verified']=True;negative[neg[0]['sha256']]['verified']=True
      native={'scope':'native_replay_only','positive_sha256':pos['sha256'],'negative_sha256':neg[0]['sha256'],'severity':neg[1]['Severity'],'ci_run':run_id,'commit':commit}
    rules.append({'id':rule['id'],'status':status,'source_status':rule['status'],'reason':rule.get('reason'),'source_inventory':rule.get('source_inventory'),'fixtures':fixtures,'native_replay':native})
   profiles.append({'standard':standard,'profile':profile['profile'],'syntax':profile['syntax'],'document_identifier':profile['document_identifier'],'rules':rules})
 references=[]
 if reference_root is not None:
  cen=reference_root/'cen-official-rule-comparison'/'comparison.json'
  kosit=reference_root/'kosit-reference-comparison'/'comparison.json'
  official=json.loads(cen.read_text()); comparisons=json.loads(kosit.read_text())
  if not isinstance(official,dict) or not isinstance(official.get('cases'),list) or not isinstance(comparisons,list): raise ValueError('Invalid reference comparison evidence')
  references=[{'kind':'CEN official rule assertions','artifact':'cen-official-rule-comparison/comparison.json','sha256':hashlib.sha256(cen.read_bytes()).hexdigest(),'cases':official['caseCount'],'mismatches':official['mismatchCount'],'execution_errors':official.get('executionErrors',{})}, {'kind':'KoSIT reference comparison','artifact':'kosit-reference-comparison/comparison.json','sha256':hashlib.sha256(kosit.read_bytes()).hexdigest(),'cases':len(comparisons),'mismatches':sum(x.get('match') is not True for x in comparisons)}]
 counts=Counter(r['status'] for p in profiles for r in p['rules'])
 return {'schema_version':1,'repository':repository,'commit':commit,'ci_run':run_id,'evidence_kind':'checksum-verified corpus with native CI replay; not independent conformance proof','status_counts':{name:counts[name] for name in ('verified','unsupported','unresolved','unreachable','not_applicable')},'profiles':profiles,'reference_evidence':references,'limitations':['Verified means a matched native positive and exact-rule negative replay, not independent conformance.','Normative text and unlisted requirements are not inferred from discovered identifiers.']}
def main():
 p=argparse.ArgumentParser();p.add_argument('--root',required=True,type=Path);p.add_argument('--repository',required=True);p.add_argument('--run-id',required=True);p.add_argument('--commit',required=True);p.add_argument('--reference',type=Path);p.add_argument('--json',required=True,type=Path);p.add_argument('--markdown',required=True,type=Path);a=p.parse_args()
 data=build(a.root,a.repository,a.run_id,a.commit,a.reference);a.json.write_text(json.dumps(data,indent=2,ensure_ascii=False)+'\n')
 lines=['# Rule evidence inventory','','CI run: '+a.run_id+'; commit: '+a.commit,'','Verified counts represent matched native replay only, not independent conformance.','','| Profile | Native verified | Unresolved | Unreachable | Not applicable |','| --- | ---: | ---: | ---: | ---: |']
 for profile in data['profiles']:
  counts=Counter(r['status'] for r in profile['rules']);lines.append('| '+profile['profile']+' | '+str(counts['verified'])+' | '+str(counts['unresolved'])+' | '+str(counts['unreachable'])+' | '+str(counts['not_applicable'])+' |')
 for reference in data['reference_evidence']:
  lines += ['', reference['kind']+': '+str(reference['cases'])+' cases; '+str(reference['mismatches'])+' mismatches. Run-level evidence, not per-rule independent proof.']
 lines+=['','No percentage or conformance claim can be inferred from this inventory.'];a.markdown.write_text('\n'.join(lines)+'\n')
if __name__=='__main__':main()
