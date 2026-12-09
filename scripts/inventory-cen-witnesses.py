#!/usr/bin/env python3
"""Index upstream VEFA expectations as static metadata, without replay."""
import hashlib,json,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
archive=Path('var/upstream/cen/source.zip'); out=Path('docs/validation/inventories'); ns={'v':'http://difi.no/xsd/vefa/validator/1.0'}
sha=lambda b:hashlib.sha256(b).hexdigest()
with zipfile.ZipFile(archive) as z:
 root=z.namelist()[0]
 for profile,folder in [('en16931-ubl-invoice','Invoice-unit-UBL'),('en16931-ubl-creditnote','CreditNote-unit-UBL'),('en16931-cii','cii')]:
  p=out/f'{profile}-1.3.17.json';doc=json.loads(p.read_text()); cases=[]
  for name in sorted(z.namelist()):
   if not name.startswith(root+'test/'+folder+'/') or not name.endswith('.xml'):continue
   data=z.read(name); tree=ET.fromstring(data)
   for ordinal,test in enumerate(tree.findall('v:test',ns),1):
    expectations=[]
    for assertion in test.findall('v:assert',ns):
     for element in assertion:
      kind=element.tag.rsplit('}',1)[-1]
      if kind in ('success','error','warning','fatal'):
       expectations.append({'kind':kind,'rule_id':(element.text or '').strip()})
    cases.append({'source_path':name[len(root):], 'source_file_sha256':sha(data),'test_ordinal':ordinal,'expectations':expectations})
  by_id={}
  for case in cases:
   for e in case['expectations']:
    by_id.setdefault(e['rule_id'],[]).append({'source_path':case['source_path'],'source_file_sha256':case['source_file_sha256'],'test_ordinal':case['test_ordinal'],'expected':e['kind']})
  for rule in doc['assertions']:
   rule['upstream_declared_cases']=by_id.get(rule['id'],[])
  doc['upstream_witness_source']={'path':'test/'+folder,'commit':doc['source_commit'],'source_archive_sha256':sha(archive.read_bytes()),'qualification':'Upstream-declared targeted expectations, not observed replay; snippets may not be full XSD-valid documents. No XRechnung equivalence is inferred.'}
  doc['upstream_unmapped_expectations']=[{'rule_id':id,'cases':matches} for id,matches in sorted(by_id.items()) if id not in {r['id'] for r in doc['assertions']}]
  p.write_text(json.dumps(doc,indent=2,ensure_ascii=False)+'\n')
