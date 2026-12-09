#!/usr/bin/env python3
"""Capture Invoice/CreditNote source candidates and their declared local witnesses."""
import json
from pathlib import Path
from xml.etree import ElementTree as ET
inv=Path('docs/validation/inventories');contract=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/profile-contract.json').read_text());gap=json.loads((inv/'peppol-bis-billing-rule-gaps.json').read_text());by_type={}
for key,profile in contract['profiles'].items():
 expected='Invoice' if key=='invoice' else 'CreditNote';rows=[]
 applicability=json.loads((inv/('peppol-bis-billing-'+key+'-applicability-3.0.22.json')).read_text())
 by_id={}
 for item in applicability['rule_ids']:by_id.setdefault(item['id'],[]).append(item)
 for r in gap['rules']:
  def selected(c):
   p=Path(c['path'])
   return p.is_file() and ET.parse(p).getroot().tag.rsplit('}',1)[-1]==expected
  pos=[c for c in r['local_full_positive'] if selected(c)];neg=[c for c in r['local_full_negative'] if selected(c)]
  rows.append({'id':r['id'],'applicability':[{'source_family':a['source_family'],'document_scope':a['document_scope'],'selected_for_profile':a['selected_for_profile']} for a in by_id.get(r['id'],[])],'local_positive':pos,'local_negative':neg,'pair_status':'both_declared_unverified' if pos and neg else 'positive_missing' if neg else 'negative_missing' if pos else 'positive_and_negative_missing','needed_work':'Resolve source context and profile applicability; add any missing targeted full-document witnesses and replay under #81.'})
 by_type[key]={'syntax':profile['syntax'],'document_identifiers':profile['documentIdentifiers'],'process_identifiers':profile['processIdentifiers'],'schema':profile['schema'],'rules':rows}
(inv/'peppol-scenario-rule-gaps-3.0.22.json').write_text(json.dumps({'contract':'resources/validation-rules/resources/validation-rules/peppol/3.0.22/profile-contract.json','source_inventory':'docs/validation/inventories/peppol-bis-billing-3.0.22.json','profiles':by_type},indent=2)+'\n')
