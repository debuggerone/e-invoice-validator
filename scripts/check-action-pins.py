#!/usr/bin/env python3
"""Reject mutable external actions; local reusable workflows remain relative."""
import re,sys
from pathlib import Path
root=Path(sys.argv[1]).resolve() if len(sys.argv)>1 else Path(__file__).resolve().parents[1]
files=sorted((root/'.github'/'workflows').glob('*.yml'))+sorted((root/'.github'/'actions').glob('*/action.yml'))
if not files: raise SystemExit('No workflows or actions found')
errors=[]
for path in files:
 for line_no,line in enumerate(path.read_text().splitlines(),1):
  match=re.search(r'^\s*(?:-\s+)?uses:\s*([^\s#]+)',line)
  if not match: continue
  ref=match.group(1).strip("'\"")
  if ref.startswith('./'): continue
  if not re.fullmatch(r'[^@\s]+@[0-9a-f]{40}',ref): errors.append(f'{path.relative_to(root)}:{line_no}: unpinned action {ref}')
if errors:
 print('\n'.join(errors),file=sys.stderr);raise SystemExit(1)
print(f'External actions are pinned to full commit SHAs in {len(files)} workflow/action files')
