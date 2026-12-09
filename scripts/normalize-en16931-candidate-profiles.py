#!/usr/bin/env python3
"""Bind project-authored EN UBL rule candidates to their actual target profile."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
identity='urn:cen.eu:en16931:2017'
for profile in ('en16931-ubl-invoice','en16931-ubl-creditnote'):
 folder=Path('tests/Conformance/generated')/profile/'rule-complex'
 manifest_path=folder/'manifest.json';manifest=json.loads(manifest_path.read_text())
 for case in manifest['cases']:
  path=folder/case['path'];tree=ET.parse(path);root=tree.getroot();node=root.find(cbc+'CustomizationID')
  if node is None:raise ValueError('Missing customization identifier: '+str(path))
  if node.text!=identity:
   node.text=identity;path.write_bytes(ET.tostring(root,encoding='utf-8',xml_declaration=True))
  case['sha256']=hashlib.sha256(path.read_bytes()).hexdigest()
 manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
