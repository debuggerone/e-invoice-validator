#!/usr/bin/env python3
"""Capture FeRD profile metadata from independently obtained hash-matching assets."""
from inventory_metadata import publish, load, compact
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET

root=Path('var/upstream/zugferd/landrix')
manifest=json.loads(Path('resources/validation-rules/resources/validation-rules/zugferd/2.5.2/manifest.json').read_text())
out=Path('docs/validation/inventories');out.mkdir(parents=True,exist_ok=True)
sha=lambda b:hashlib.sha256(b).hexdigest()
xsl='{http://www.w3.org/1999/XSL/Transform}';svrl='{http://purl.oclc.org/dsdl/svrl}'
commit='8399f5459df34b2af9cae0d613870649b3f17a58'
tree=json.loads(Path('var/upstream/zugferd/landrix-tree.json').read_text())
mirror_paths=[x['path'] for x in tree['tree']]
for profile,issue,label in [('MINIMUM',22,'minimum'),('BASICWL',23,'basic-wl'),('BASIC',24,'basic'),('EN16931',25,'comfort'),('EXTENDED',26,'extended')]:
 assets=[]
 for key,entry in manifest['artifacts'].items():
  if not key.startswith(profile+'-'): continue
  content=(root/entry['path']).read_bytes(); digest=sha(content)
  if digest!=entry['sha256']: raise ValueError(f'{key}: source does not match FeRD manifest')
  relative=entry['path'].split('/',1)[1]
  mirror_path=next(p for p in mirror_paths if p.startswith('Schema/factur-x-1.09.2/') and ('_Factur-X_1.09.2_'+profile+'/') in p and p.endswith('/'+relative))
  assets.append({'key':key,'path':entry['path'],'sha256':digest,'official_source':entry['source'],'mirror_path':mirror_path})
  if key==profile+'-4': rules_data=content; rules_path=entry['path']
  if key==profile+'-5': codes_data=content; codes_path=entry['path']
 rules=[]
 def visit(node,context=None,mode=None):
  if node.tag==xsl+'template': context=node.get('match'); mode=node.get('mode')
  if node.tag in (svrl+'failed-assert',svrl+'successful-report'):
   attrs={x.get('name'):''.join(x.itertext()).strip() for x in node.findall(xsl+'attribute') if x.get('name') in ('id','flag','role')}
   rules.append({'id':node.get('id') or attrs.get('id'),'severity':node.get('flag') or attrs.get('flag'), 'role':node.get('role') or attrs.get('role'),'kind':node.tag[len(svrl):],'template_match':context,'template_mode':mode,'constant_true':node.get('test','').strip() in ('true()','true( )'),'witness_status':'not established'})
  for child in node: visit(child,context,mode)
 visit(ET.fromstring(rules_data))
 code_root=ET.fromstring(codes_data)
 lists=[{'id':node.get('id'),'entry_count':len(node.findall('enumeration'))} for node in code_root.findall('cl')]
 doc={'schema_version':1,'issue':issue,'profile':profile,'profile_label':label,'version':'ZUGFeRD 2.5.2 / Factur-X 1.09.2','profile_identity':manifest['profiles'][profile]['documentIdentifiers'],'official_manifest':'resources/validation-rules/resources/validation-rules/zugferd/2.5.2/manifest.json','mirror_repository':'https://github.com/LandrixSoftware/validator-configuration-zugferd','mirror_commit':commit,'asset_provenance':'Each mirrored asset was accepted only when its byte SHA-256 equalled the official archive-derived manifest entry.','selection':'Literal SVRL output nodes in this profile XSLT; no runtime execution or witness coverage asserted. Missing flags are null rather than an assumed severity.','rule_asset':rules_path,'codelist_asset':codes_path,'assets':assets,'code_lists':lists,'assertions':rules}
 publish(out/f'zugferd-{label}-2.5.2.json',doc)
