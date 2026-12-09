#!/usr/bin/env python3
"""Capture all KoSIT XRechnung scenario identities, assets and overrides."""
import hashlib,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
p=Path('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip');sha=lambda b:hashlib.sha256(b).hexdigest();ns={'s':'http://www.xoev.de/de/validator/framework/1/scenarios'}
with zipfile.ZipFile(p) as z:
 xml=z.read('scenarios.xml');root=ET.fromstring(xml);items=[]
 for scenario in root.findall('s:scenario',ns):
  name=scenario.findtext('s:name',namespaces=ns)
  if not name or not name.startswith('EN16931 XRechnung'):continue
  match=scenario.findtext('s:match',namespaces=ns) or '';identities=re.findall(r"'([^']+)'",match);syntax='ubl-invoice' if 'UBL Invoice' in name else 'ubl-creditnote' if 'UBL CreditNote' in name else 'cii' if '(CII)' in name else None
  schema=scenario.findtext('s:validateWithXmlSchema/s:resource/s:location',namespaces=ns)
  rules=[e.findtext('s:resource/s:location',namespaces=ns) for e in scenario.findall('s:validateWithSchematron',ns)]
  overrides=[{'rule_id':id,'level':e.get('level')} for e in scenario.findall('s:createReport/s:customLevel',ns) for id in (e.text or '').split()]
  items.append({'name':name,'syntax':syntax,'document_identifiers':identities,'selector_sha256':sha(match.encode()),'schema':{'path':schema,'sha256':sha(z.read(schema))},'rule_assets':[{'path':r,'sha256':sha(z.read(r))} for r in rules],'severity_overrides':overrides,'standard_inventory':f'xrechnung-{syntax}-source-runtime-2026-08-31.json','limitations':'Same asset IDs do not prove equal rule activation across distinct scenario selectors.'})
 result={'source_url':'https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31','archive_sha256':sha(p.read_bytes()),'scenario_asset_sha256':sha(xml),'scenarios':items}
 Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').write_text(json.dumps(result,indent=2)+'\n')
