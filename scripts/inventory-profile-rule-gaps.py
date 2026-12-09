#!/usr/bin/env python3
"""Index declared local fixture targets and upstream fragment expectations by source rule ID.

This records metadata only: it does not execute rules or validate XML documents.
"""
from inventory_metadata import publish, load, compact
import collections, json
from pathlib import Path

root=Path('.')
inv=root/'docs/validation/inventories'
profiles=[
 (21,'peppol-bis-billing','peppol-bis-billing-3.0.22.json'),
 (22,'zugferd-minimum','zugferd-minimum-2.5.2.json'),
 (23,'zugferd-basic-wl','zugferd-basic-wl-2.5.2.json'),
 (24,'zugferd-basic','zugferd-basic-2.5.2.json'),
 (25,'zugferd-comfort','zugferd-comfort-2.5.2.json'),
 (26,'zugferd-extended','zugferd-extended-2.5.2.json'),
 (27,'en16931-ubl-invoice','en16931-ubl-invoice-1.3.17.json'),
 (28,'en16931-ubl-creditnote','en16931-ubl-creditnote-1.3.17.json'),
 (29,'en16931-cii','en16931-cii-1.3.17.json'),
 (30,'xrechnung-ubl-invoice','xrechnung-ubl-invoice-2026-08-31.json'),
 (31,'xrechnung-ubl-creditnote','xrechnung-ubl-creditnote-2026-08-31.json'),
 (32,'xrechnung-cii','xrechnung-cii-2026-08-31.json'),
]
for issue,profile,source_name in profiles:
 source=load(inv/source_name)
 manifest_path=(root/'tests/fixtures/en16931-cii/manifest.json' if issue==29 else root/'tests/Conformance/generated'/profile/'manifest.json')
 manifest=json.loads(manifest_path.read_text())
 cases=manifest.get('cases',manifest.get('fixtures',[])); targeted=collections.defaultdict(list); unassigned=[]; baselines=[]
 for case in cases:
  path=manifest_path.parent/(case.get('path') or case.get('file'))
  valid=case.get('expectedValid',case.get('expected',{}).get('validationValid'))
  ids=set(case.get('ruleIds') or [])
  if case.get('expectedRule'):ids.add(case['expectedRule'])
  if case.get('target',{}).get('rule'):ids.add(case['target']['rule'])
  entry={'path':str(path),'declared_sha256':case.get('xmlSha256') or case.get('sha256'),'file_present':path.is_file(),'expected_valid':valid,'expected_severity':case.get('expectedSeverity') or case.get('target',{}).get('severity'),'verified':case.get('verified',case.get('ruleIdsVerified',False))}
  if not ids:unassigned.append(entry)
  if valid is True:baselines.append(entry)
  for id in sorted(ids):targeted[id].append(entry)
 extra=root/'tests/Conformance/generated'/profile/'vefa-adapted'/'manifest.json'
 if extra.exists():
  extra_data=json.loads(extra.read_text())
  for case in extra_data['cases']:
   path=extra.parent/case['path']
   entry={'path':str(path),'declared_sha256':case['sha256'],'file_present':path.is_file(),'expected_valid':case['expectedRuleOutcome']=='success','expected_severity':case.get('expectedSeverity'),'verified':False,'qualification':'Rule-specific expectation only; overall document validity is unknown. Adapted from VEFA, not a byte-copy.','upstream_source':case['upstreamSourcePath'],'upstream_test_ordinal':case['upstreamTestOrdinal']}
   targeted[case['expectedRule']].append(entry)
 presence=root/'tests/Conformance/generated'/profile/'rule-presence'/'manifest.json'
 if presence.exists():
  for case in json.loads(presence.read_text())['cases']:
   path=presence.parent/case['path']
   entry={'path':str(path),'declared_sha256':case['sha256'],'file_present':path.is_file(),'expected_valid':case['expectedRuleOutcome']=='success','expected_severity':case.get('expectedSeverity'),'expected_stage':case.get('expectedStage','schematron'),'verified':False,'qualification':'Rule-specific expectation only; overall document validity, context firing and schema handling are unknown.','source_xsl_sha256':case['sourceXslSha256']}
   targeted[case['expectedRule']].append(entry)
 for corpus in ('rule-direct','rule-complex','codelist-static','rule-structure','rule-supplemental','rule-kosit'):
  direct=root/'tests/Conformance/generated'/profile/corpus/'manifest.json'
  if direct.exists():
   for case in json.loads(direct.read_text())['cases']:
    if corpus=='rule-kosit' and case.get('expectedSpecificationId','urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0')!='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0':continue
    path=direct.parent/case['path']
    entry={'path':str(path),'declared_sha256':case['sha256'],'file_present':path.is_file(),'expected_valid':case['expectedRuleOutcome']=='success','expected_severity':case.get('expectedSeverity'),'verified':False,'qualification':'Rule-specific expectation only; full document validity, context firing and schema stop behaviour are unknown.','expected_stage':case.get('expectedStage','schematron'),'source_sha256':case.get('sourceSha256') or case.get('sourceRuntimeSha256') or case.get('sourceRuleSha256')}
    targeted[case['expectedRule']].append(entry)
 for shared_name in ('business-field-static-candidates.json','scenario-business-static-candidates.json','ubl-cr-static-candidates.json','ubl-sr-static-candidates.json','ubl-sr-context-static-candidates.json','peppol-national-static-candidates.json'):
  shared=Path('docs/validation/inventories')/shared_name
  if shared.exists():
   shared_data=json.loads(shared.read_text())
   folders=({'en16931-ubl-invoice':['en16931-ubl-invoice'],'en16931-ubl-creditnote':['en16931-ubl-creditnote'],'xrechnung-ubl-invoice':['en16931-xrechnung-ubl-invoice'],'xrechnung-ubl-creditnote':['en16931-xrechnung-ubl-creditnote'],'peppol-bis-billing':['peppol-bis-billing-invoice','peppol-bis-billing-creditnote']}).get(profile,[])
   for group in shared_data['profiles']:
    if group['profile'] not in folders:continue
    for case in group['rules']:
     if case['status']!='pair_materialized_unverified':continue
     for kind in ('positive','negative'):
      item=case[kind];path=Path(item['path'])
      entry={'path':str(path),'declared_sha256':item['sha256'],'file_present':path.is_file(),'expected_valid':kind=='positive','expected_severity':item.get('severity'),'expected_stage':item.get('expected_stage','schematron'),'verified':False,'qualification':'Rule-specific root-context candidate, generated in XSD sequence order; full validity and outcome require CI replay.','source_sha256':case['source_sha256']}
      if entry not in targeted[case['id']]:targeted[case['id']].append(entry)

 for cii_shared_name in ('business-field-static-candidates.json','scenario-business-static-candidates.json','cii-structural-static-candidates.json','cii-cardinality-static-candidates.json','cii-datatype-context-static-candidates.json'):
  cii_shared=Path('docs/validation/inventories')/cii_shared_name
  if cii_shared.exists():
   cii_data=json.loads(cii_shared.read_text())
   cii_folders=({'en16931-cii':['en16931-cii'],'xrechnung-cii':['en16931-xrechnung-cii'],'zugferd-basic-wl':['zugferd-basic-wl'],'zugferd-basic':['zugferd-basic'],'zugferd-comfort':['zugferd-comfort'],'zugferd-extended':['zugferd-extended']}).get(profile,[])
   for group in cii_data['profiles']:
    if group['profile'] not in cii_folders:continue
    for case in group['rules']:
     if case['status']!='pair_materialized_unverified':continue
     for kind in ('positive','negative'):
      item=case[kind];path=Path(item['path'])
      entry={'path':str(path),'declared_sha256':item['sha256'],'file_present':path.is_file(),'expected_valid':kind=='positive','expected_severity':item.get('severity'),'expected_stage':item.get('expected_stage','schematron'),'verified':False,'qualification':'Rule-specific CII context activated using XSD sequence metadata; full validity and outcome require CI replay.','source_sha256':case['source_sha256']}
      if entry not in targeted[case['id']]:targeted[case['id']].append(entry)

 for datatype_name in ('datatype-static-candidates.json','datatype-xsd-first-static-candidates.json'):
  datatype=Path('docs/validation/inventories')/datatype_name
  if not datatype.exists():continue
  folders=({'en16931-ubl-invoice':['en16931-ubl-invoice'],'en16931-ubl-creditnote':['en16931-ubl-creditnote'],'en16931-cii':['en16931-cii'],'xrechnung-ubl-invoice':['en16931-xrechnung-ubl-invoice'],'xrechnung-ubl-creditnote':['en16931-xrechnung-ubl-creditnote'],'xrechnung-cii':['en16931-xrechnung-cii'],'peppol-bis-billing':['peppol-bis-billing-invoice','peppol-bis-billing-creditnote'],'zugferd-basic-wl':['zugferd-basic-wl'],'zugferd-basic':['zugferd-basic'],'zugferd-comfort':['zugferd-comfort'],'zugferd-extended':['zugferd-extended']}).get(profile,[])
  for group in json.loads(datatype.read_text())['profiles']:
   if group['profile'] not in folders:continue
   for case in group['rules']:
    if case['status']!='pair_materialized_unverified':continue
    for kind in ('positive','negative'):
     item=case[kind];path=Path(item['path'])
     entry={'path':str(path),'declared_sha256':item['sha256'],'file_present':path.is_file(),'expected_valid':kind=='positive','expected_severity':item.get('severity'),'expected_stage':item.get('expected_stage','schematron'),'verified':False,'qualification':'Rule-specific datatype candidate with selected source context and pinned XSD attributes; full validity and outcome require CI replay.','source_sha256':case['source_sha256']}
     if entry not in targeted[case['id']]:targeted[case['id']].append(entry)
 bounds_path=Path('docs/validation/inventories/ubl-sr-xsd-bounds.json');xsd_exclusions={}
 if profile=='zugferd-minimum':
  minimum_bounds=json.loads(Path('docs/validation/inventories/zugferd-minimum-xsd-exclusions.json').read_text())
  xsd_exclusions={proof['id']:[{**proof,'schema_sha256':minimum_bounds['schema_sha256'],'schema_asset':minimum_bounds['schema_asset']}] for proof in minimum_bounds['proofs']}
 if profile=='zugferd-basic':
  basic_bounds=json.loads(Path('docs/validation/inventories/zugferd-basic-business-xsd-exclusions.json').read_text())
  xsd_exclusions={proof['id']:[{**proof,'schema_sha256':basic_bounds['schema_sha256'],'schema_asset':basic_bounds['schema_asset'],'runtime_sha256':basic_bounds['runtime_sha256']}] for proof in basic_bounds['proofs']}
 if bounds_path.exists():
  folders=({'en16931-ubl-invoice':['en16931-ubl-invoice'],'en16931-ubl-creditnote':['en16931-ubl-creditnote'],'xrechnung-ubl-invoice':['en16931-xrechnung-ubl-invoice'],'xrechnung-ubl-creditnote':['en16931-xrechnung-ubl-creditnote'],'peppol-bis-billing':['peppol-bis-billing-invoice','peppol-bis-billing-creditnote']}).get(profile,[])
  groups=[g for g in json.loads(bounds_path.read_text())['profiles'] if g['profile'] in folders]
  if groups:
   common=set.intersection(*({proof['id'] for proof in group['proofs']} for group in groups))
   xsd_exclusions={rid:[proof for group in groups for proof in group['proofs'] if proof['id']==rid] for rid in common}
 grouped=collections.defaultdict(list)
 reports=[]
 source_assertions=list(source['assertions'])
 if issue in (27,28,29):
  release=inv/f'{profile}-source-runtime-1.3.17.json'
  if release.exists():
   runtime=load(release);known={a['id'] for a in source_assertions}
   for a in runtime['rule_ids']:
    if a['id'] and a['id'] not in known:
     source_assertions.append({'id':a['id'],'kind':'assert','severity':a['runtime'][0]['severity'] if a['runtime'] else None,'template_match':None,'source_asset':str(release),'constant_true':False})
 for a in source_assertions:
  if a.get('id'):grouped[a['id']].append(a)
  else:reports.append({k:a.get(k) for k in ('kind','template_match','template_mode')})
 result=[]
 proof_file=root/'tests/Conformance/generated'/profile/'rule-supplemental/manifest.json'
 proofs={item['id']:item for item in json.loads(proof_file.read_text()).get('unreachableFailures',[])} if proof_file.exists() else {}
 folder=({'xrechnung-cii':'en16931-xrechnung-cii','xrechnung-ubl-invoice':'en16931-xrechnung-ubl-invoice','xrechnung-ubl-creditnote':'en16931-xrechnung-ubl-creditnote'}).get(profile,profile)
 scenario_proofs=load(inv/'scenario-rule-exclusions.json').get(folder,{})
 for id,occurrences in sorted(grouped.items()):
  static=targeted.get(id,[]); pos=[c for c in static if c['expected_valid'] is True and c['file_present']];neg=[c for c in static if c['expected_valid'] is False and c['file_present']]
  fragments=[]
  for a in occurrences:
   for e in a.get('upstream_declared_cases',[]):
    if e not in fragments:fragments.append(e)
  work=[]
  is_const=all(a.get('kind')=='assert' and a.get('constant_true') for a in occurrences)
  if id in xsd_exclusions:
   proof_path=Path('docs/validation/inventories/zugferd-minimum-xsd-exclusions.json') if profile=='zugferd-minimum' else Path('docs/validation/inventories/zugferd-basic-business-xsd-exclusions.json') if profile=='zugferd-basic' else bounds_path
   reach={'status':'unreachable_by_schema','reason':xsd_exclusions[id][0]['reason'],'proof_inventory':str(proof_path),'proofs':xsd_exclusions[id]}
   work.append('Use the explicit schema-stop case and a separate direct-rule comparison in #81; no full schema-valid negative is claimed.')
  elif id in scenario_proofs:
   item=scenario_proofs[id]
   reach={'status':'unreachable_as_failure_in_source' if item['status']=='unreachable_as_source_failure' else item['status'],'reason':item['reason'],'verified_asset_sha256':item['source_sha256']}
  elif id in proofs:
   proof=proofs[id]
   reach={'status':'unreachable_as_failure_in_source','reason':proof['reason'],'verified_asset_sha256':proof['sourceSha256'],'predicate_sha256':proof['predicateSha256']}
  elif is_const:
   reach={'status':'unreachable_as_failure_in_source','reason':'Every recorded assertion for this ID has literal true() as its test; a negative XML cannot make that assertion fail.'}
   work.append('Decide whether an upstream correction or an independent implementation is needed before a negative assertion witness is possible.')
  else:
   reach={'status':'not_established','reason':'Source context and predicates have not been proven reachable with an XSD-valid document.'}
   if not pos:work.append('Create a full static positive XML explicitly targeting this ID, or document why it cannot be reached.')
   if not neg:work.append('Create a full static negative XML explicitly targeting this ID, or document why it cannot be reached.')
  contexts=[a.get('context') or a.get('template_match') for a in occurrences]
  applicability={'status':'needs_context_reconciliation','reason':'Determine applicability from the recorded rule context, document type, scenario and schema constraints.'}
  if issue in (22,23,24,25,26):
   applicability={'status':'profile_transform','reason':'Present in this hash-matched profile transform; conditional context and XSD reachability still require analysis.'}
  elif issue in (27,28,30,31):
   roots=set(); resolvable=True
   for context in contexts:
    if not context: resolvable=False; break
    for branch in context.split('|'):
     branch=branch.strip()
     if branch.startswith('/ubl:Invoice'): roots.add('invoice')
     elif branch.startswith('/cn:CreditNote'): roots.add('creditnote')
     else: resolvable=False
   selected='invoice' if issue in (27,30) else 'creditnote'
   if resolvable and roots:
    applicability={'status':'root_context_includes_profile' if selected in roots else 'root_context_excludes_profile','reason':'Every source context branch starts at an explicit UBL document root; evaluate predicates and scenario activation separately.','source_document_roots':sorted(roots)}
  elif issue in (29,32):
   applicability={'status':'syntax_transform','reason':'The occurrence belongs to the selected CII syntax transform; evaluate its recorded context, predicates and schema reachability.'}
  if applicability['status']=='root_context_excludes_profile':
   work=[item for item in work if not item.startswith('Create a full static')]
   work.append('Confirm the root-specific exclusion from this profile; a profile witness is needed only if that classification changes.')
  work.append('Resolve the context and profile applicability; record schema interactions and overlapping rule IDs.')
  if static:work.append('Confirm each declared fixture target and expected severity during the separately tracked native replay.')
  if fragments:work.append('Assess whether the upstream VEFA rule snippets can be adapted into full profile XML cases; their declarations are not observed outcomes.')
  result.append({'id':id,'source_occurrences':len(occurrences),'contexts':contexts,'source_severities':sorted({a.get('severity') or 'unspecified' for a in occurrences}),'applicability':applicability,'reachability':reach,'local_full_positive':pos,'local_full_negative':neg,'unverified_other_local_targets':[c for c in static if c not in pos and c not in neg],'upstream_rule_fragments':fragments,'local_pair_status':'both_declared_unverified' if pos and neg else 'positive_missing' if neg else 'negative_missing' if pos else 'positive_and_negative_missing','needed_work':work})
 doc={'schema_version':1,'issue':issue,'profile':profile,'source_inventory':str(inv/source_name),'fixture_manifest':str(manifest_path),'method':'Declared target IDs are taken only from the manifest, not inferred from filenames. Presence and target declarations do not establish valid full documents, applicability, reachability, observed outcomes or coverage. An untargeted positive baseline is not assigned to every rule. VEFA expectations are separately identified rule fragments.','unassigned_local_fixtures':unassigned,'unassigned_positive_baselines':baselines,'unmapped_local_rule_targets':[{'id':k,'fixtures':v} for k,v in sorted(targeted.items()) if k not in grouped],'idless_source_reports':reports,'rules':result}
 publish(inv/f'{profile}-rule-gaps.json',doc)
