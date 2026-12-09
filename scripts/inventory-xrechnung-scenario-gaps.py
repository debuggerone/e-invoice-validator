#!/usr/bin/env python3
"""Map every packaged XRechnung scenario to its own unresolved rule-ID inventory."""
import json,re
from pathlib import Path
inv=Path('docs/validation/inventories');scenarios=json.loads((inv/'xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios'];out=[]
for s in scenarios:
 source=json.loads((inv/s['standard_inventory']).read_text());rules=[]
 suffix=re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-')
 applicability=json.loads((inv/('xrechnung-'+suffix+'-applicability-2026-08-31.json')).read_text())
 applicable={(r['source_family'],r['id']):r for r in applicability['rule_ids']}
 standard_name={'ubl-invoice':'EN16931 XRechnung (UBL Invoice)','ubl-creditnote':'EN16931 XRechnung (UBL CreditNote)','cii':'EN16931 XRechnung (CII)'}[s['syntax']]
 base=json.loads((inv/('xrechnung-'+s['syntax']+'-rule-gaps.json')).read_text())
 base_by_id={r['id']:r for r in base['rules']}
 for family in ('cen_rule_ids','xrechnung_rule_ids'):
  for entry in source[family]:
   known=base_by_id.get(entry['id'],{}) if s['name']==standard_name else {}
   a=applicable.get(('cen' if family=='cen_rule_ids' else 'xrechnung',entry['id']),{})
   rules.append({'id':entry['id'],'family':family,'source_runtime_status':entry['status'],'applicability':a.get('document_scope','runtime_only_source_context_unavailable'),'selected_for_syntax':a.get('selected_for_profile'),'local_positive':known.get('local_full_positive',[]),'local_negative':known.get('local_full_negative',[]),'witness_status':known.get('local_pair_status','scenario_specific_pair_missing'),'needed_work':'Resolve scenario-specific context and code-list applicability; add missing targeted full-document witnesses and replay under #81.'})
 out.append({'name':s['name'],'syntax':s['syntax'],'document_identifiers':s['document_identifiers'],'rule_assets':s['rule_assets'],'severity_overrides':s['severity_overrides'],'rules':rules})
(inv/'xrechnung-all-scenario-rule-gaps-2026-08-31.json').write_text(json.dumps({'scope':'Per-scenario source ID candidates; no assumptions of equivalence or coverage.','scenarios':out},indent=2)+'\n')
