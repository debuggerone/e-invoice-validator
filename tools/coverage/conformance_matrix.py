#!/usr/bin/env python3
"""Index checksum-verified discovery corpora without promoting candidates to proof."""
import argparse, json, subprocess, sys
from collections import Counter
from pathlib import Path
STANDARDS=('en16931','xrechnung','zugferd','peppol')
STATUS={'candidate_pair':'unresolved','not_applicable_to_syntax':'not_applicable','not_applicable_to_profile':'not_applicable','unreachable_as_source_failure':'unreachable','unreachable_by_schema':'unreachable'}
def build(root, repository, run_id, commit):
 profiles=[]
 for standard in STANDARDS:
  corpus=root/standard/'corpus'
  subprocess.run([sys.executable,'scripts/verify-release-rule-corpus.py',str(corpus),standard],check=True,stdout=subprocess.DEVNULL)
  manifest=json.loads((corpus/'manifest.json').read_text())
  for profile in manifest['profiles']:
   rules=[]
   for rule in profile['rules']:
    status=STATUS[rule['status']]
    fixtures=[]
    for expected in ('positive','negative'):
     for item in rule.get(expected,[]):
      fixtures.append({'path':item['path'],'sha256':item['sha256'],'expected':expected,'expected_stage':item.get('expected_stage'),'expected_severity':item.get('severity'),'verified':False})
    rules.append({'id':rule['id'],'status':status,'source_status':rule['status'],'reason':rule.get('reason'),'source_inventory':rule.get('source_inventory'),'fixtures':fixtures})
   profiles.append({'standard':standard,'profile':profile['profile'],'syntax':profile['syntax'],'document_identifier':profile['document_identifier'],'rules':rules})
 counts=Counter(r['status'] for p in profiles for r in p['rules'])
 return {'schema_version':1,'repository':repository,'commit':commit,'ci_run':run_id,'evidence_kind':'checksum-verified candidate corpus, not rule-by-rule conformance proof','status_counts':{name:counts[name] for name in ('verified','unsupported','unresolved','unreachable','not_applicable')},'profiles':profiles,'limitations':['Candidate files and expected outcomes are not independent replay proof.','Normative text and unlisted requirements are not inferred from discovered identifiers.','Per-rule verified status requires separate confirmed replay evidence.']}
def main():
 p=argparse.ArgumentParser();p.add_argument('--root',required=True,type=Path);p.add_argument('--repository',required=True);p.add_argument('--run-id',required=True);p.add_argument('--commit',required=True);p.add_argument('--json',required=True,type=Path);p.add_argument('--markdown',required=True,type=Path);a=p.parse_args()
 data=build(a.root,a.repository,a.run_id,a.commit);a.json.write_text(json.dumps(data,indent=2,ensure_ascii=False)+'\n')
 lines=['# Rule evidence inventory','','CI run: '+a.run_id+'; commit: '+a.commit,'','Candidate corpora have been checksum-verified. Candidates are not independently replay-verified.','','| Profile | Unresolved | Unreachable | Not applicable |','| --- | ---: | ---: | ---: |']
 for profile in data['profiles']:
  counts=Counter(r['status'] for r in profile['rules']);lines.append('| '+profile['profile']+' | '+str(counts['unresolved'])+' | '+str(counts['unreachable'])+' | '+str(counts['not_applicable'])+' |')
 lines+=['','No percentage or conformance claim can be inferred from this inventory.'];a.markdown.write_text('\n'.join(lines)+'\n')
if __name__=='__main__':main()
