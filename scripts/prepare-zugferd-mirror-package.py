#!/usr/bin/env python3
"""Materialize the five FeRD profiles from pinned, byte-matched public copies."""
import argparse,hashlib,json,pathlib,tempfile,urllib.parse,urllib.request

COMMIT='8399f5459df34b2af9cae0d613870649b3f17a58'
BASE='https://raw.githubusercontent.com/LandrixSoftware/validator-configuration-zugferd/'+COMMIT+'/'
MANIFEST=pathlib.Path('resources/validation-rules/resources/validation-rules/zugferd/2.5.2/manifest.json')
INVENTORIES=pathlib.Path('docs/validation/inventories')

def main():
 p=argparse.ArgumentParser();p.add_argument('destination',type=pathlib.Path);args=p.parse_args()
 dest=args.destination.resolve()
 if dest.exists():raise FileExistsError(dest)
 manifest=json.loads(MANIFEST.read_text()); mirrors={}
 for label in ('minimum','basic-wl','basic','comfort','extended'):
  inventory=json.loads((INVENTORIES/f'zugferd-{label}-2.5.2.json').read_text())
  if inventory['mirror_commit']!=COMMIT:raise ValueError('Unexpected mirror commit')
  for item in inventory['assets']:
   if item['key'] in mirrors:raise ValueError('Duplicate mirrored asset')
   mirrors[item['key']]=item
 if len(mirrors)!=30 or set(mirrors)!=set(manifest['artifacts']):raise ValueError('Expected exactly 30 locked assets')
 dest.parent.mkdir(parents=True,exist_ok=True)
 with tempfile.TemporaryDirectory(dir=dest.parent) as temp:
  bundle=pathlib.Path(temp)/'bundle';bundle.mkdir()
  for key,entry in manifest['artifacts'].items():
   mirror=mirrors[key]
   if entry['sha256']!=mirror['sha256'] or entry['path']!=mirror['path']:raise ValueError('Inventory/manifest mismatch: '+key)
   rel=pathlib.PurePosixPath(entry['path']);upstream=pathlib.PurePosixPath(mirror['mirror_path'])
   if rel.is_absolute() or '..' in rel.parts or upstream.is_absolute() or '..' in upstream.parts:raise ValueError('Unsafe asset path')
   req=urllib.request.Request(BASE+urllib.parse.quote(str(upstream)),headers={'User-Agent':'e-invoice-validator-rule-assets'})
   with urllib.request.urlopen(req,timeout=60) as response:data=response.read(32*1024*1024+1)
   if len(data)>32*1024*1024 or hashlib.sha256(data).hexdigest()!=entry['sha256']:raise ValueError('Asset SHA-256 mismatch: '+key)
   target=bundle.joinpath(*rel.parts);target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
  (bundle/'manifest.json').write_bytes(MANIFEST.read_bytes());bundle.rename(dest)
 print('Prepared five profile packages from 30 SHA-matched technical source files')
if __name__=='__main__':main()
