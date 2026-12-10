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
  replay_path=root/standard/'corpus-replay.json'
  replay_bytes=replay_path.read_bytes()
  replay_hash=hashlib.sha256(replay_bytes).hexdigest()
  replay=json.loads(replay_bytes)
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
    if status=='unresolved' and observed and observed.get('matched') is True:
     positive_result = (observed.get('positiveWithoutDiagnostic') is True or
                        isinstance(observed.get('constrainedPositive'),dict) or
                        isinstance(observed.get('cvdPositive'),dict))
     if observed.get('status') != rule['status'] or not positive_result or observed.get('negativeDiagnostic') is not True:
      raise ValueError('Inconsistent successful replay: '+profile['profile']+'/'+rule['id'])
     positive_proof=(observed.get('positiveEvidence') or observed.get('reusedPositive') or
                     observed.get('constrainedPositive') or observed.get('cvdPositive'))
     positive_fixtures={f['sha256']:f for f in fixtures if f['expected']=='positive'}
     if positive_proof==observed.get('positiveEvidence'):
      positive_ok=(positive_proof and positive_proof.get('kind')=='complete-valid-positive' and
                   positive_proof.get('documentSha256') in positive_fixtures and
                   positive_proof.get('profile')==profile['document_identifier'] and
                   positive_proof.get('complete') is True)
     elif positive_proof==observed.get('reusedPositive'):
      positive_ok=(positive_proof and positive_proof.get('documentSha256') and
                   positive_proof.get('stylesheetSha256') and positive_proof.get('activePattern') and
                   positive_proof.get('firedRuleContext'))
     else:
      positive_ok=(positive_proof and positive_proof.get('documentSha256') in positive_fixtures and
                   positive_proof.get('kind') in ('source-and-runtime-context-conflict','cvd-separate-classification-locations'))
     negative_proof=observed.get('negativeEvidence')
     negative_fixtures={f['sha256']:f for f in fixtures if f['expected']=='negative'}
     negative_hash=(negative_proof or {}).get('documentSha256') or (negative_proof or {}).get('sha256')
     fixture=negative_fixtures.get(negative_hash)
     rule_matches=(negative_proof or {}).get('rule')==rule['id']
     severity_matches=fixture and (negative_proof or {}).get('severity')==fixture['expected_severity']
     cvd=(negative_proof or {}).get('kind')=='cvd-separate-classification-locations'
     if positive_ok and fixture and ((rule_matches and severity_matches) or (cvd and observed.get('cvdNegative')==negative_proof)):
      complete_pair=(positive_proof.get('kind')=='complete-valid-positive' and
                     negative_proof.get('kind')=='complete-rule-diagnostic' and
                     negative_proof.get('profile')==profile['document_identifier'] and
                     negative_proof.get('complete') is True)
      status='verified' if complete_pair else 'replay_matched'
      if complete_pair:
       positive_fixtures[positive_proof['documentSha256']]['verified']=True
       fixture['verified']=True
      native={'scope':'native_replay_report','ci_run':run_id,'commit':commit,
              'report':'corpus-replay.json','report_sha256':replay_hash,
              'positive_evidence':positive_proof,'negative_evidence':negative_proof}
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
 return {'schema_version':1,'repository':repository,'commit':commit,'ci_run':run_id,'evidence_kind':'checksum-verified corpus with native CI replay; not independent conformance proof','status_counts':{name:counts[name] for name in ('verified','replay_matched','unsupported','unresolved','unreachable','not_applicable')},'profiles':profiles,'reference_evidence':references,'limitations':['Verified requires a matching manifest fixture, complete valid positive and exact-rule negative diagnostic among recorded observations.','Replay matched reports the native replay verdict and retains special-case evidence; observations may be truncated and this category can include partial transforms or constrained positive cases.','Neither category proves independent conformance.','Normative text and unlisted requirements are not inferred from discovered identifiers.']}
def main():
 p=argparse.ArgumentParser();p.add_argument('--root',required=True,type=Path);p.add_argument('--repository',required=True);p.add_argument('--run-id',required=True);p.add_argument('--commit',required=True);p.add_argument('--reference',type=Path);p.add_argument('--json',required=True,type=Path);p.add_argument('--markdown',required=True,type=Path);a=p.parse_args()
 data=build(a.root,a.repository,a.run_id,a.commit,a.reference);a.json.write_text(json.dumps(data,indent=2,ensure_ascii=False)+'\n')
 lines=['# Rule evidence inventory','','CI run: '+a.run_id+'; commit: '+a.commit,'','Native verified requires complete matching observations. Replay matched records additional successful native replay verdicts, including partial or constrained evidence. See JSON for each case and its replay report. Neither category establishes independent conformance.','','| Profile | Native verified | Replay matched | Unresolved | Unreachable | Not applicable |','| --- | ---: | ---: | ---: | ---: | ---: |']
 for profile in data['profiles']:
  counts=Counter(r['status'] for r in profile['rules']);lines.append('| '+profile['profile']+' | '+str(counts['verified'])+' | '+str(counts['replay_matched'])+' | '+str(counts['unresolved'])+' | '+str(counts['unreachable'])+' | '+str(counts['not_applicable'])+' |')
 for reference in data['reference_evidence']:
  lines += ['', reference['kind']+': '+str(reference['cases'])+' cases; '+str(reference['mismatches'])+' mismatches. Run-level evidence, not per-rule independent proof.']
 lines+=['','No percentage or conformance claim can be inferred from this inventory.'];a.markdown.write_text('\n'.join(lines)+'\n')
if __name__=='__main__':main()
