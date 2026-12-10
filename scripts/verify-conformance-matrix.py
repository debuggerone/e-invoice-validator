#!/usr/bin/env python3
"""Reject wrong-run, incomplete or overstated conformance inventory artifacts."""
import json,sys
from collections import Counter
from pathlib import Path
if len(sys.argv)!=4: raise SystemExit('Usage: verify-conformance-matrix.py FILE RUN_ID COMMIT')
d=json.loads(Path(sys.argv[1]).read_text()); run,commit=sys.argv[2:]
if d.get('schema_version')!=1 or d.get('ci_run')!=run or d.get('commit')!=commit: raise SystemExit('Inventory identity mismatch')
profiles=d.get('profiles',[])
if len(profiles)!=18 or {x.get('standard') for x in profiles}!={'en16931','xrechnung','zugferd','peppol'}: raise SystemExit('Incomplete profile inventory')
counts=Counter()
for profile in profiles:
 for rule in profile['rules']:
  status=rule['status']; counts[status]+=1
  if status not in ('verified','unresolved','unreachable','not_applicable'): raise SystemExit('Unsupported rule status')
  evidence=rule.get('native_replay')
  marked=[f for f in rule.get('fixtures',[]) if f.get('verified') is True]
  if status=='verified':
   if not evidence or evidence.get('scope')!='native_replay_only' or evidence.get('ci_run')!=run or evidence.get('commit')!=commit: raise SystemExit('Missing native replay provenance')
   pos=[f for f in marked if f.get('expected')=='positive' and f.get('sha256')==evidence.get('positive_sha256')]
   neg=[f for f in marked if f.get('expected')=='negative' and f.get('sha256')==evidence.get('negative_sha256') and f.get('expected_severity')==evidence.get('severity')]
   if not pos or not neg: raise SystemExit('Native replay fixture mismatch')
  elif evidence or marked: raise SystemExit('Unresolved rule claims verification')
for status in ('verified','unsupported','unresolved','unreachable','not_applicable'):
 if d['status_counts'].get(status)!=counts[status]: raise SystemExit('Inventory count mismatch')
print('Conformance inventory identity and status claims verified')
