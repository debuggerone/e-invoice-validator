#!/usr/bin/env python3
"""Inventory declared unverified candidates; never executes a validator."""
import collections,json,re
from pathlib import Path
INV=Path('docs/validation/inventories'); ROOT=Path('tests/Conformance/generated')
PROFILES=('en16931-cii','en16931-ubl-invoice','en16931-ubl-creditnote','xrechnung-cii','xrechnung-ubl-invoice','xrechnung-ubl-creditnote','zugferd-minimum','zugferd-basic-wl','zugferd-basic','zugferd-comfort','zugferd-extended')
WANTED=re.compile(r'^BR-(?:\d|CO-|DEC-|FORM|FXEXT-|CII-DT-)')
shared=json.loads((INV/'business-field-static-candidates.json').read_text()); groups={x['profile']:x for x in shared['profiles']}
result=[]
for profile in PROFILES:
 source_file=next(INV.glob(profile+'-source-runtime-*.json')); source=json.loads(source_file.read_text()); rows=source.get('rule_ids',source.get('cen_rule_ids',[]))+source.get('xrechnung_rule_ids',[])
 available=collections.defaultdict(set)
 for manifest_path in (ROOT/profile).glob('*/manifest.json'):
  manifest=json.loads(manifest_path.read_text())
  for case in manifest.get('cases',[]):
   rule=case.get('expectedRule'); outcome=case.get('expectedRuleOutcome')
   if rule and outcome in ('success','error'): available[rule].add(outcome)
 alias={'xrechnung-cii':'en16931-xrechnung-cii','xrechnung-ubl-invoice':'en16931-xrechnung-ubl-invoice','xrechnung-ubl-creditnote':'en16931-xrechnung-ubl-creditnote'}.get(profile,profile)
 for row in groups.get(alias,{}).get('rules',[]):
  if row.get('status')=='pair_materialized_unverified': available[row['id']].update(('success','error'))
 pair=[]; constant=[]; missing=[]
 for row in rows:
  rule=row.get('id',''); runtime=row.get('runtime',[])
  if not runtime or not WANTED.match(rule): continue
  if available[rule]=={'success','error'}: pair.append(rule)
  elif all(x.get('constant_true') for x in runtime): constant.append({'id':rule,'reason':'runtime assertion is constant true; negative assertion is unreachable'})
  else: missing.append(rule)
 result.append({'profile':profile,'sourceInventory':str(source_file),'pairedUnverified':sorted(set(pair)),'negativeUnreachableConstantTrue':sorted(constant,key=lambda x:x['id']),'withoutCandidatePair':sorted(set(missing))})
(INV/'business-rule-candidate-gaps.json').write_text(json.dumps({'qualification':'Static candidate metadata only. Candidate presence is not validation evidence; no XSD, rule or CI execution.', 'profiles':result},indent=2)+'\n')
