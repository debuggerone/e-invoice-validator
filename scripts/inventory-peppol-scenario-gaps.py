#!/usr/bin/env python3
"""Index declared witnesses and explicit exclusions per Peppol document syntax."""
import json
from pathlib import Path
from scenario_inventory_common import INV,json_file,static_witnesses,scenario_proofs,summarize
contract=json_file('resources/validation-rules/resources/validation-rules/peppol/3.0.22/profile-contract.json');gap=json_file(str(INV/'peppol-bis-billing-rule-gaps.json'));by_type={}
for key,profile in contract['profiles'].items():
 folder='peppol-bis-billing-'+key;identity=profile['documentIdentifiers'][0];processes=tuple(profile['processIdentifiers']);applicability=json_file(str(INV/(folder+'-applicability-3.0.22.json')));by_id={}
 for item in applicability['rule_ids']:by_id.setdefault(item['id'],[]).append(item)
 pairs=static_witnesses(folder,identity,key,'peppol-bis-billing',processes=processes,legacy_gap=gap);exclusions,bounds=scenario_proofs(folder,identity);rows=[]
 for r in gap['rules']:
  contexts=by_id.get(r['id'],[]);selected=False if contexts and all(a.get('selected_for_profile') is False for a in contexts) else True
  decision=summarize(r['id'],pairs,exclusions,bounds,selected)
  rows.append({'id':r['id'],'applicability':[{'source_family':a['source_family'],'document_scope':a['document_scope'],'selected_for_profile':a['selected_for_profile']} for a in contexts],
               'local_positive':decision['positive'],'local_negative':decision['negative'],'pair_status':decision['status'],'proof':decision['proof']})
 missing=sorted({r['id'] for r in rows if r['pair_status']=='not_fully_declared'})
 by_type[key]={'syntax':profile['syntax'],'document_identifiers':profile['documentIdentifiers'],'process_identifiers':profile['processIdentifiers'],'schema':profile['schema'],'rules':rows,'not_fully_declared_ids':missing}
(INV/'peppol-scenario-rule-gaps-3.0.22.json').write_text(json.dumps({'contract':'resources/validation-rules/resources/validation-rules/peppol/3.0.22/profile-contract.json','source_inventory':'docs/validation/inventories/peppol-bis-billing-3.0.22.json','qualification':'Scenario-bound candidate declarations and source/schema exclusions; no rule execution.','profiles':by_type},indent=2)+'\n')
for key,profile in by_type.items():print('peppol-bis-billing-'+key+': '+(', '.join(profile['not_fully_declared_ids']) or '(keine)'))
