#!/usr/bin/env python3
"""Capture release and UBL schema metadata; does not execute validation."""
from inventory_metadata import publish, load, compact
import hashlib,json,zipfile
from xml.etree import ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest()
lock=json.loads(Path('resources/rule-packages.lock.json').read_text())
release=Path('var/upstream/cen/en16931-ubl-1.3.17.zip');ko=Path('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip')
for file,name in [(release,release.name),(ko,ko.name)]:
 expected=next(x for x in lock['packages'] if x['name']==name)
 if sha(file.read_bytes())!=expected['sha256']:raise ValueError('Package hash differs from lock: '+name)
with zipfile.ZipFile(release) as z,zipfile.ZipFile(ko) as k:
 xsl='{http://www.w3.org/1999/XSL/Transform}';svrl='{http://purl.oclc.org/dsdl/svrl}'
 emitted=[]
 for template in ET.fromstring(z.read('xslt/EN16931-UBL-validation.xslt')).iter(xsl+'template'):
  for node in template.iter(svrl+'failed-assert'):
   fields={c.get('name'):''.join(c.itertext()).strip() for c in node.findall(xsl+'attribute') if c.get('name') in ('id','flag')}
   emitted.append({'id':node.get('id') or fields.get('id'),'severity':node.get('flag') or fields.get('flag'),'template_match':template.get('match'),'template_mode':template.get('mode')})
 assets=[{'path':n,'sha256':sha(z.read(n))} for n in z.namelist() if not n.endswith('/') and (n.endswith('.sch') or n.endswith('.xslt'))]
 schemas=[{'path':n,'sha256':sha(k.read(n))} for n in k.namelist() if n.startswith('resources/ubl/2.1/xsd/') and n.endswith('.xsd')]
 content={'issue':27,'profile':'en16931-ubl-invoice','version':'1.3.17','cen_release_url':next(x['url'] for x in lock['packages'] if x['name']==release.name),'cen_release_sha256':sha(release.read_bytes()),'cen_assets':assets,'runtime_rule_assertions':emitted,'runtime_rule_entrypoint':'xslt/EN16931-UBL-validation.xslt','runtime_schema_source':'KoSIT v2026-08-31','runtime_schema_archive_sha256':sha(ko.read_bytes()),'runtime_schema_entrypoint':'resources/ubl/2.1/xsd/maindoc/UBL-Invoice-2.1.xsd','runtime_schema_assets':schemas,'note':'Asset capture only. Reconcile preprocessed source IDs with compiled XSLT, conditional invoice applicability, XSD closure and embedded code lists before claiming completeness.'}
 source=load(Path('docs/validation/inventories/en16931-ubl-invoice-1.3.17.json'))
 a={r['id'] for r in emitted};b={r['id'] for r in source['assertions']}
 content['source_compiled_id_reconciliation']={'compiled_only':sorted(a-b),'source_only':sorted(b-a),'compiled_occurrences':len(emitted),'compiled_unique':len(a),'source_unique':len(b),'note':'Set comparison does not establish profile applicability or equivalent predicates.'}
 publish(Path('docs/validation/inventories/en16931-ubl-invoice-release-assets-1.3.17.json'),content)
