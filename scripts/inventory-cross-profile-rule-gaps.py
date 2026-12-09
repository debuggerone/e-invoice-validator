#!/usr/bin/env python3
"""Index rule IDs and gap records by profile; never merge different rulebook versions."""
import json
from pathlib import Path
inv=Path('docs/validation/inventories');profiles=[]
for p in sorted(inv.glob('*-rule-gaps.json')):
 if p.name=='cross-profile-rule-gaps.json':continue
 d=json.loads(p.read_text());source=json.loads(Path(d['source_inventory']).read_text());rules=[]
 for r in d['rules']:
  rules.append({'id':r['id'],'applicability':r['applicability']['status'],'reachability':r['reachability']['status'],'pair_status':r['local_pair_status'],'declared_positive_count':len(r['local_full_positive']),'declared_negative_count':len(r['local_full_negative']),'upstream_fragment_count':len(r['upstream_rule_fragments'])})
 profiles.append({'issue':d['issue'],'profile':d['profile'],'version':source.get('version'),'source_inventory':d['source_inventory'],'source_runtime_reconciliations':[str(x) for x in sorted(inv.glob(d['profile']+'-source-runtime-*.json'))],'gap_register':str(p),'idless_source_report_count':len(d['idless_source_reports']),'unmapped_local_rule_targets':d['unmapped_local_rule_targets'],'rules':rules})
result={'schema_version':1,'issue':33,'scope':'Profiles inventoried for issues 21–32; full product support matrix, XSD and code-list parity still require reconciliation. A rule ID in different profiles or versions is a distinct source occurrence, not necessarily equivalent. Counts are declarations, not observed outcomes.','profiles':sorted(profiles,key=lambda p:p['issue'])}
(inv/'cross-profile-rule-gaps.json').write_text(json.dumps(result,indent=2,ensure_ascii=False)+'\n')
