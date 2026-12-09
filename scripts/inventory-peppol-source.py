#!/usr/bin/env python3
"""Capture locked Peppol Schematron metadata without executing it."""
from inventory_metadata import publish, load, compact
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
p=Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22'); lock=json.loads((p/'source-lock.json').read_text()); cl=json.loads((p/'codelists.lock.json').read_text())
ns={'s':'http://purl.oclc.org/dsdl/schematron'};rules=[];assets=[]
for f in lock['files']:
 data=(Path('var/upstream/peppol')/Path(f['path']).name).read_bytes();digest=hashlib.sha256(data).hexdigest()
 if digest!=f['sha256']:raise ValueError('Peppol source SHA mismatch')
 assets.append({'path':f['path'],'url':f['url'],'sha256':digest})
 tree=ET.fromstring(data)
 for pat in tree.findall('s:pattern',ns):
  for rule in pat.findall('s:rule',ns):
   for e in rule:
    if e.tag not in (f"{{{ns['s']}}}assert",f"{{{ns['s']}}}report"):continue
    rules.append({'id':e.get('id'),'severity':e.get('flag') or e.get('role'),'pattern':pat.get('id'),'context':rule.get('context'),'kind':e.tag.rsplit('}',1)[-1],'constant_true':e.get('test','').strip() in ('true()','true( )'),'source_path':f['path'],'source_sha256':digest})
doc={'schema_version':1,'issue':21,'profile':'peppol-bis-billing','version':lock['version'],'upstream':lock['upstream'],'source_commit':lock['commit'],'assets':assets,'code_lists_lock':str(p/'codelists.lock.json'),'code_lists':cl,'selection':'All literal source assertions/reports. Profile and country conditions, compiled output equivalence and runtime reachability require reconciliation.','assertions':rules}
publish(Path('docs/validation/inventories/peppol-bis-billing-3.0.22.json'),doc)
