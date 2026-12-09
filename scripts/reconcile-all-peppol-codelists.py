#!/usr/bin/env python3
"""Compare pinned list IDs against literal sets found in mapped rule predicates.

Literal sets are candidates; an indeterminate result means the expression has
conditions or transforms that this source-only comparison cannot decide.
"""
import argparse,hashlib,json,re,xml.etree.ElementTree as ET
from pathlib import Path
SCH='{http://purl.oclc.org/dsdl/schematron}';CL='{urn:fdc:difi.no:2017:vefa:structure:CodeList-1}'
PROJECT=Path(__file__).resolve().parents[1]

def main():
 p=argparse.ArgumentParser();p.add_argument('--rules',type=Path,required=True);p.add_argument('--codelists',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args()
 shared=PROJECT/'resources/validation-rules/resources/validation-rules/peppol/3.0.22';lock=json.loads((shared/'codelists.lock.json').read_text());source_lock=json.loads((shared/'source-lock.json').read_text());mapping=json.loads((PROJECT/'resources/peppol-codelist-rule-map.json').read_text());nodes={}
 for source in source_lock['files']:
  data=(a.rules/Path(source['path']).name).read_bytes()
  if len(data)!=source['size'] or hashlib.sha256(data).hexdigest()!=source['sha256']:raise ValueError('Rule SHA mismatch: '+source['path'])
  for n in ET.fromstring(data).iter(SCH+'assert'):
   if n.get('id'):nodes.setdefault(n.get('id'),[]).append(n)
 reports=[]
 for item in lock['files']:
  data=(a.codelists/item['path']).read_bytes()
  if len(data)!=item['size'] or hashlib.sha256(data).hexdigest()!=item['sha256']:raise ValueError('List SHA mismatch: '+item['path'])
  document=ET.fromstring(data);values=[x.text for x in document.findall(CL+'Code/'+CL+'Id')]
  if not values or any(not x for x in values) or len(values)!=len(set(values)):raise ValueError('Empty, invalid or duplicate list IDs: '+item['path'])
  reference=set(values);ids=sorted(set(r for m in mapping['mappings'] if m['list']==item['path'] for r in m['rules']));comparisons=[]
  for id in ids:
   if id not in nodes:raise ValueError('Mapped rule missing from source: '+id)
   options=[]
   for node in nodes[id]:
    for literal in re.findall(r"contains\(\s*'\s+([^']+?)\s+'\s*,",node.get('test','')):
     parts=literal.split()
     if len(parts)>1 and len(parts)==len(set(parts)):
      got=set(parts);options.append({'literal_sha256':hashlib.sha256(literal.encode()).hexdigest(),'count':len(got),'missing_from_rule_count':len(reference-got),'extra_in_rule_count':len(got-reference)})
   exact=any(x['missing_from_rule_count']==0 and x['extra_in_rule_count']==0 for x in options)
   comparisons.append({'rule_id':id,'status':'exact_literal_set_found' if exact else 'requires_expression_review','literal_candidates':options})
  reports.append({'path':item['path'],'sha256':item['sha256'],'count':len(reference),'mapped_rule_ids':ids,'comparisons':comparisons,'status':'mapped' if ids else 'no_declared_mapping'})
 report={'scope':'Static literal candidates, not an XPath evaluator or a validator replay; unmatched or conditional rules require review.','lists':reports}
 a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(report,indent=2)+'\n')
if __name__=='__main__':main()
