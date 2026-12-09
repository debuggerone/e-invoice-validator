#!/usr/bin/env python3
"""Capture locked code-list identities and declared rule mappings, without validation."""
import hashlib,json,re
from xml.etree import ElementTree as ET
from pathlib import Path
lock=Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/codelists.lock.json');mapping=Path('resources/peppol-codelist-rule-map.json')
doc=json.loads(lock.read_text());m=json.loads(mapping.read_text());entries=[]
source_files=[Path('var/upstream/peppol/CEN-EN16931-UBL.sch'),Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch')]
sepa_rules=[]
for file in source_files:
 for node in ET.parse(file).getroot().iter('{http://purl.oclc.org/dsdl/schematron}assert'):
  if re.search(r"['\"]SEPA['\"]",node.get('test','')) and node.get('id'):sepa_rules.append(node.get('id'))
for item in doc['files']:
 path=Path('var/upstream/peppol/codelists')/Path(item['path']).name;digest=hashlib.sha256(path.read_bytes()).hexdigest()
 if digest!=item['sha256']:raise ValueError('Code list hash mismatch: '+item['path'])
 refs=[x['rules'] for x in m['mappings'] if x['list']==item['path']]
 entries.append({'path':item['path'],'url':item['url'],'sha256':digest,'mapped_rule_ids':sorted(set(r for group in refs for r in group)),'mapping_status':'declared association; semantic parity requires separate analysis' if refs else 'exact SEPA literal referenced by listed rules; assess semantic parity' if item['path'].endswith('/SEPA.xml') and sepa_rules else 'no mapping declared; inspect source and any indirect references','literal_reference_rule_ids':sorted(set(sepa_rules)) if item['path'].endswith('/SEPA.xml') else []})
result={'version':'3.0.22','source_commit':doc['commit'],'license':doc['license'],'rule_mapping_source':str(mapping),'lists':entries,'limitation':'List contents and source expressions are not redistributed. Code-list identity does not establish semantic parity or runtime coverage.'}
Path('docs/validation/inventories/peppol-codelists-3.0.22.json').write_text(json.dumps(result,indent=2)+'\n')
