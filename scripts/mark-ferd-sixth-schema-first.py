#!/usr/bin/env python3
"""Bind observed XSD-first negatives to direct original-rule replay, not success."""
import hashlib,json
from pathlib import Path
rows=json.loads(Path('var/ci/sixth/zugferd-verify/zugferd-candidate-results.json').read_text()); groups={}
for row in rows:
 if row.get('matched') is not False or row.get('expectedRuleOutcome')!='error' or row.get('actualComplete') is not False:continue
 if not any(i.get('Stage')=='xsd' and i.get('Severity')=='error' for i in row.get('issues',[])):continue
 profile=row.get('profile','');parts=row.get('fixture','').split('/')
 if not profile.startswith('zugferd-') or len(parts)!=2 or parts[0] not in ('rule-presence','rule-complex','rule-structure','rule-supplemental'):continue
 groups.setdefault((profile,parts[0]),{})[(parts[1],row['sha256'])]=row['expectedRule']
for (profile,folder),selected in groups.items():
 path=Path('tests/Conformance/generated')/profile/folder/'manifest.json';data=json.loads(path.read_text());modified=False
 for entry in data['cases']:
  key=(entry['path'],entry['sha256']);rule=selected.get(key)
  if rule is None or rule!=entry.get('expectedRule') or entry.get('expectedRuleOutcome')!='error':continue
  raw=(path.parent/entry['path']).read_bytes()
  if hashlib.sha256(raw).hexdigest()!=entry['sha256']:continue
  entry['expectedStage']='xsd';entry['schemaStageEvidence']='GitHub Actions 48259993065: XSD stop observed; original target ID and severity must independently replay.';modified=True
 if modified:path.write_text(json.dumps(data,indent=2)+'\n')
