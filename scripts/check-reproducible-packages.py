#!/usr/bin/env python3
"""Compare all package members, ignoring ZIP metadata such as timestamps."""
import hashlib,json,sys,zipfile
from pathlib import Path
if len(sys.argv)!=3: raise SystemExit('Usage: check-reproducible-packages.py FIRST SECOND')
policy=json.loads((Path(__file__).resolve().parents[1]/'resources/compatibility/packages.json').read_text())
count=len(policy['packages'])+len(policy.get('additions',{}))
def inventory(folder):
 out={}
 for path in sorted(Path(folder).glob('*.nupkg')):
  with zipfile.ZipFile(path) as archive:
   names=archive.namelist()
   if len(names)!=len(set(names)): raise ValueError('Duplicate ZIP member: '+path.name)
   out[path.name]={name:hashlib.sha256(archive.read(name)).hexdigest() for name in sorted(names)}
 if len(out)!=count: raise ValueError(f'Expected exactly {count} SDK NuGet packages')
 return out
first,second=map(inventory,sys.argv[1:])
if first!=second: raise SystemExit('Clean build package members differ')
print(f'All {count} clean build packages have identical member names and contents')
