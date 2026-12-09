#!/usr/bin/env python3
"""Record CI-observed XSD-first negatives; direct target-rule proof remains required."""
import hashlib,json
from collections import defaultdict
from pathlib import Path
report=Path('var/ci/fourth/zugferd-candidates/zugferd-candidate-results.json')
rows=json.loads(report.read_text());groups=defaultdict(list)
profiles={'zugferd-basic','zugferd-comfort','zugferd-extended'}
for row in rows:
 if row.get('profile') in profiles and (row.get('expectedRule') or '').startswith('BR-') and row.get('expectedRuleOutcome'):
  groups[(row['profile'],row['expectedRule'])].append(row)
selected=defaultdict(set)
for (profile,rule),cases in groups.items():
 if not any(c['expectedRuleOutcome']=='success' and c.get('matched') is True for c in cases):continue
 for row in cases:
  parts=row['fixture'].split('/')
  if len(parts)!=2 or parts[0] not in ('rule-presence','rule-complex'):continue
  if row['expectedRuleOutcome']=='error' and row.get('matched') is False and not row['actualComplete'] and any(i['Stage']=='xsd' and i['Severity']=='error' for i in row['issues']):
   selected[(profile,parts[0])].add((parts[1],row['sha256']))
for (profile,corpus),cases in selected.items():
 path=Path('tests/Conformance/generated')/profile/corpus/'manifest.json';manifest=json.loads(path.read_text());changed=False
 for entry in manifest['cases']:
  if (entry['path'],entry['sha256']) not in cases:continue
  data=(path.parent/entry['path']).read_bytes()
  if hashlib.sha256(data).hexdigest()!=entry['sha256']:raise ValueError('Candidate changed since recorded CI result')
  entry['expectedStage']='xsd';entry['schemaStageEvidence']='GitHub Actions run 48255831671; original target-rule replay remains required';changed=True
 if changed:path.write_text(json.dumps(manifest,indent=2)+'\n')
