#!/usr/bin/env python3
"""Index declared witnesses and explicit exclusions for each KoSIT scenario.

This is metadata inventory only: no schemas, XSLTs or invoice rules are run.
"""
import json,re
from pathlib import Path
from scenario_inventory_common import INV,json_file,static_witnesses,scenario_proofs,summarize

scenarios=json_file(str(INV/'xrechnung-all-scenarios-2026-08-31.json'))['scenarios'];out=[]
for scenario in scenarios:
 folder=re.sub('[^a-z0-9]+','-',scenario['name'].lower()).strip('-');kind='cii' if scenario['syntax']=='cii' else 'creditnote' if scenario['syntax']=='ubl-creditnote' else 'invoice'
 profile='xrechnung-'+scenario['syntax'];identity=scenario['document_identifiers'][0]
 source=json_file(str(INV/scenario['standard_inventory']));applicability=json_file(str(INV/('xrechnung-'+folder+'-applicability-2026-08-31.json')))
 applicable={(r['source_family'],r['id']):r for r in applicability['rule_ids']}
 base=json_file(str(INV/(profile+'-rule-gaps.json')));overrides={x['rule_id']:x['level'] for x in scenario['severity_overrides']}
 pairs=static_witnesses(folder,identity,kind,profile,overrides=overrides,legacy_gap=base);exclusions,bounds=scenario_proofs(folder,identity);rules=[]
 for family in ('cen_rule_ids','xrechnung_rule_ids'):
  for item in source[family]:
   ident=item['id'];a=applicable.get(('cen' if family=='cen_rule_ids' else 'xrechnung',ident),{});decision=summarize(ident,pairs,exclusions,bounds,a.get('selected_for_profile'))
   rules.append({'id':ident,'family':family,'source_runtime_status':item['status'],'applicability':a.get('document_scope','runtime_only_source_context_unavailable'),'selected_for_syntax':a.get('selected_for_profile'),
                 'local_positive':decision['positive'],'local_negative':decision['negative'],'witness_status':decision['status'],'proof':decision['proof']})
 missing=sorted({r['id'] for r in rules if r['witness_status']=='not_fully_declared'})
 out.append({'name':scenario['name'],'folder':folder,'syntax':scenario['syntax'],'document_identifiers':scenario['document_identifiers'],'rule_assets':scenario['rule_assets'],'severity_overrides':scenario['severity_overrides'],'rules':rules,'not_fully_declared_ids':missing})
(INV/'xrechnung-all-scenario-rule-gaps-2026-08-31.json').write_text(json.dumps({'scope':'Scenario-bound static declarations and source/schema exclusions; no XML validation or rule execution.','scenarios':out},indent=2)+'\n')
for group in out:print(group['folder']+': '+(', '.join(group['not_fully_declared_ids']) or '(keine)'))
