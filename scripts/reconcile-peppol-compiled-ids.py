#!/usr/bin/env python3
"""Compare pinned Peppol Schematron IDs with CI-generated SVRL XSLT IDs."""
import argparse,hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
S='{http://purl.oclc.org/dsdl/schematron}';V='{http://purl.oclc.org/dsdl/svrl}';X='{http://www.w3.org/1999/XSL/Transform}'
p=argparse.ArgumentParser();p.add_argument('--rules',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args()
lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());result=[];failed=False
for item in lock['files']:
 name=Path(item['path']).stem;src=(a.rules/(name+'.sch')).read_bytes();runtime=(a.rules/(name+'.xslt')).read_bytes();digest=hashlib.sha256(src).hexdigest()
 if digest!=item['sha256']:raise ValueError('Pinned source hash mismatch: '+name)
 source_ids={x.get('id') for x in ET.fromstring(src).iter() if x.tag in (S+'assert',S+'report') and x.get('id')};compiled_ids=set();anonymous=0;dynamic=0
 for n in ET.fromstring(runtime).iter():
  if n.tag not in (V+'failed-assert',V+'successful-report'):continue
  attrs=[x for x in n.findall(X+'attribute') if x.get('name')=='id'];id=n.get('id') or (''.join(attrs[0].itertext()).strip() if attrs else None)
  if any(list(x) for x in attrs):dynamic+=1
  if id:compiled_ids.add(id)
  else:anonymous+=1
 missing=sorted(source_ids-compiled_ids);extra=sorted(compiled_ids-source_ids);failed|=bool(missing or extra or dynamic)
 result.append({'source':item['path'],'source_sha256':digest,'compiled_sha256':hashlib.sha256(runtime).hexdigest(),'source_only_ids':missing,'compiled_only_ids':extra,'source_count':len(source_ids),'compiled_count':len(compiled_ids),'anonymous_nodes':anonymous,'dynamic_ids':dynamic})
a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps({'scope':'Rule ID set reconciliation only; does not establish predicate equivalence or rule coverage.','sources':result},indent=2)+'\n')
if failed:raise SystemExit('Peppol source/compiled ID reconciliation incomplete; inspect artifact')
