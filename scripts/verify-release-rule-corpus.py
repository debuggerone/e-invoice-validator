#!/usr/bin/env python3
"""Verify the complete CI rule-candidate corpus before release assembly."""
import argparse,hashlib,json,re
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('directory',type=Path);p.add_argument('standard',choices=('en16931','xrechnung','zugferd','peppol'));a=p.parse_args();root=a.directory.resolve();entries={}
for line in (root/'SHA256SUMS').read_text().splitlines():
 match=re.fullmatch(r'([a-f0-9]{64})  (.+)',line)
 if not match:raise ValueError('Malformed corpus checksum line')
 digest,name=match.groups();rel=Path(name)
 if rel.is_absolute() or '..' in rel.parts or name in entries:raise ValueError('Unsafe corpus checksum path')
 path=root/rel
 if path.is_symlink() or not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest()!=digest:raise ValueError('Corpus file checksum mismatch: '+name)
 entries[name]=digest
actual={p.relative_to(root).as_posix() for p in root.rglob('*') if p.is_file() and p.name!='SHA256SUMS'}
if actual!=set(entries):raise ValueError('Corpus contains unlisted or missing files')
doc=json.loads((root/'manifest.json').read_text());expected={'en16931':3,'xrechnung':8,'zugferd':5,'peppol':2}[a.standard]
if doc['standard']!=a.standard or len(doc['profiles'])!=expected or doc['implementation_gap_count']!=0:raise ValueError('Incomplete corpus profile or candidate inventory')
for profile in doc['profiles']:
 for rule in profile['rules']:
  if rule['status'] not in ('candidate_pair','not_applicable_to_syntax','not_applicable_to_profile','unreachable_as_source_failure','unreachable_by_schema'):raise ValueError('Rule lacks a candidate pair: '+profile['profile']+'/'+rule['id'])
  if rule['status']=='candidate_pair':
   if not rule['positive'] or not any(x.get('severity') for x in rule['negative']):raise ValueError('Incomplete candidate pair: '+profile['profile']+'/'+rule['id'])
   for item in rule['positive']+rule['negative']:
    if entries.get(item.get('path'))!=item.get('sha256'):raise ValueError('Unlisted candidate file: '+profile['profile']+'/'+rule['id'])
print('Verified',a.standard,'candidate corpus:',len(doc['profiles']),'profiles')
