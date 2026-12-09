#!/usr/bin/env python3
"""Assemble pinned project XML candidates and native discoveries into a corpus.

This runs in CI after discovery. A candidate is not proof of rule reachability,
positive context firing, schema validity or independent reference parity.
"""
import argparse,hashlib,json,collections,shutil
from functools import lru_cache
from xrechnung_fixture_context import NS, ci_schema, complete
from scenario_inventory_common import SHARED
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
p=argparse.ArgumentParser();p.add_argument('--seeds',type=Path,required=True);p.add_argument('--native',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--require-complete',action='store_true');p.add_argument('--write-discovery-targets',action='store_true');a=p.parse_args()
if a.output.exists():raise FileExistsError(a.output)
selection=json.loads((a.seeds/'selection.json').read_text());a.output.mkdir(parents=True);assets=a.output/'xml';assets.mkdir();profiles=[];all_missing=0
bounds_path=Path('docs/validation/inventories/ubl-sr-xsd-bounds.json')
bounds_groups={g['profile']:{proof['id']:proof for proof in g['proofs']} for g in json.loads(bounds_path.read_text())['profiles']} if bounds_path.exists() else {}
minimum_bounds=json.loads(Path('docs/validation/inventories/zugferd-minimum-xsd-exclusions.json').read_text())
bounds_groups[minimum_bounds['profile']]={proof['id']:{**proof,'reason':proof['reason']+' Pinned XSD SHA-256: '+minimum_bounds['schema_sha256']} for proof in minimum_bounds['proofs']}
basic_bounds=json.loads(Path('docs/validation/inventories/zugferd-basic-business-xsd-exclusions.json').read_text())
bounds_groups[basic_bounds['profile']]={proof['id']:{**proof,'reason':proof['reason']+' Pinned XSD SHA-256: '+basic_bounds['schema_sha256']+'; runtime SHA-256: '+basic_bounds['runtime_sha256']} for proof in basic_bounds['proofs']}
shared_groups=collections.defaultdict(list)
for name in SHARED:
 shared_path=Path('docs/validation/inventories')/name
 if shared_path.exists():
  for group in json.loads(shared_path.read_text())['profiles']:shared_groups[group['profile']].append(group)

scenario_exclusions=json.loads(Path('docs/validation/inventories/scenario-rule-exclusions.json').read_text())
ferd_tax_proofs=json.loads(Path('docs/validation/inventories/zugferd-af-ag-08-xsd-exclusions.json').read_text())['cases']
ferd_basic_wl_proofs=json.loads(Path('docs/validation/inventories/zugferd-basic-wl-business-xsd-exclusions.json').read_text())['cases']

@lru_cache(maxsize=None)
def scenario_inventory(folder, standard):
 inv=Path('docs/validation/inventories')
 if standard=='xrechnung':
  data=json.loads((inv/'xrechnung-all-scenario-rule-gaps-2026-08-31.json').read_text())
  return next(group for group in data['scenarios'] if group['folder']==folder)
 if standard=='peppol':
  data=json.loads((inv/'peppol-scenario-rule-gaps-3.0.22.json').read_text())
  return data['profiles'][folder.removeprefix('peppol-bis-billing-')]
 return None

def include(path,expected):
 path=Path(path)
 if path.is_symlink() or not path.is_file():raise ValueError('Missing or linked project candidate: '+str(path))
 data=path.read_bytes();digest=sha(data)
 if digest!=expected:raise ValueError('Candidate SHA mismatch: '+str(path))
 root=ET.fromstring(data)
 if root.tag.rsplit('}',1)[-1] not in ('Invoice','CreditNote','CrossIndustryInvoice'):raise ValueError('Not a full invoice document: '+str(path))
 dst=assets/(digest+'.xml')
 if not dst.exists():dst.write_bytes(data)
 return {'path':'xml/'+digest+'.xml','sha256':digest,'syntax_root':root.tag.rsplit('}',1)[-1]}

def eligible_static(entry,expected_root):
 path=Path(entry['path'])
 if path.is_absolute() or '..' in path.parts or not path.is_relative_to(Path('tests')):raise ValueError('Candidate outside project test corpus')
 if not path.is_file() or not entry.get('declared_sha256'):return None
 result=include(path,entry['declared_sha256'])
 if result['syntax_root']!=expected_root:return None
 result.update({'kind':'static-declaration','expected_stage':entry.get('expected_stage','schematron'),'source_sha256':entry.get('source_sha256') or entry.get('source_xsl_sha256'),'severity':entry.get('expected_severity'),'verified':False})
 return result

@lru_cache(maxsize=None)
def completed_xrechnung(digest, cvd):
 data=complete(ci_schema(),(assets/(digest+'.xml')).read_bytes(),cvd)
 completed=sha(data);path=assets/(completed+'.xml')
 if not path.exists():path.write_bytes(data)
 return {'path':'xml/'+completed+'.xml','sha256':completed,'derived_from_sha256':digest,'kind':'completed-xrechnung-context'}

# These examples need related terms in the same invoice (VAT representative,
# adjustments, direct debit, VAT rate or exemption). Derive fresh documents for
# each scenario and require the new identity and the new validation result.
related_contexts = {
    'BR-18','BR-19','BR-20','BR-56','BR-CL-07','BR-CL-19','BR-CL-20','BR-CL-22',
    'BR-CO-23','BR-CO-24','UBL-SR-22','UBL-SR-23','BR-DE-20','BR-DE-25-a',
    'BR-DE-25-b','PEPPOL-EN16931-R041','PEPPOL-EN16931-R042','PEPPOL-EN16931-R061'
}
tax_contexts = ('BR-IC-', 'BR-O-', 'BR-AF-', 'BR-AE-', 'BR-DEC-')

@lru_cache(maxsize=None)
def scenario_rules(folder):
    scenario = scenario_inventory(folder, 'xrechnung')
    return scenario, {r['id']: r for r in scenario['rules']}

@lru_cache(maxsize=None)
def project_scenario_fixture(source_path, digest, source_identity, target_identity, cvd, context):
    if not Path(source_path).is_relative_to('tests/Conformance/generated'):
        raise ValueError('Scenario seed outside project fixtures')
    raw = Path(source_path).read_bytes()
    if sha(raw) != digest:
        raise ValueError('Unexpected scenario seed digest')
    root = ET.fromstring(raw)
    identifier = (root.find('rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID', NS)
                  if root.tag.endswith('}CrossIndustryInvoice') else root.find('cbc:CustomizationID', NS))
    if identifier is None or identifier.text != source_identity:
        raise ValueError('Unexpected scenario seed identity')
    identifier.text = target_identity
    cii = root.tag.endswith('}CrossIndustryInvoice')
    if context in ('BR-CL-19','BR-CL-20'):
        expected_indicator = 'true' if context == 'BR-CL-20' else 'false'
        code = 'FC' if context == 'BR-CL-20' else '95'
        tx = 'rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeSettlement/'
        adj = tx+'ram:SpecifiedTradeAllowanceCharge' if cii else 'cac:AllowanceCharge'
        flag = 'ram:ChargeIndicator/udt:Indicator' if cii else 'cbc:ChargeIndicator'
        existing = root.find(adj,NS)
        if existing is None or existing.findtext(flag,namespaces=NS) != expected_indicator:
            return None
        ci_schema().path(root, adj + ('/ram:ReasonCode' if cii else '/cbc:AllowanceChargeReasonCode'), value=code)
    if context == 'BR-CL-22':
        tx = 'rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeSettlement/'
        tax = tx+'ram:ApplicableTradeTax/' if cii else 'cac:TaxTotal/cac:TaxSubtotal/cac:TaxCategory/'
        category = root.findtext(tax+('ram:CategoryCode' if cii else 'cbc:ID'),namespaces=NS)
        if category != 'O':
            return None
        ci_schema().path(root, tax+('ram:ExemptionReasonCode' if cii else 'cbc:TaxExemptionReasonCode'), value='VATEX-EU-O')
    data = complete(ci_schema(), ET.tostring(root, encoding='utf-8'), cvd)
    output_digest = sha(data)
    path = assets/(output_digest+'.xml')
    if not path.exists():
        path.write_bytes(data)
    return {'path':'xml/'+path.name,'sha256':output_digest,'derived_from_sha256':digest,
            'seed_profile':source_identity,'document_identifier':target_identity,'kind':'scenario-specific-derivative',
            'syntax_root':root.tag.rsplit('}',1)[-1],'verified':False}

def related_documents(scenario, identity, rule_id, positive, negative):
    if rule_id not in related_contexts and not rule_id.startswith(tax_contexts):
        return
    base_folder = 'en16931-xrechnung-' + scenario['syntax']
    base, rules = scenario_rules(base_folder)
    if base['rule_assets'] != scenario['rule_assets']:
        return
    cvd = '-cvd-' in scenario['folder']
    # R041/R042 require an allowance/charge with the amount, basis and percentage
    # present together. Decimal precision examples exercise these same fields.
    supplementary = {
        'PEPPOL-EN16931-R041':['BR-DEC-02','BR-DEC-25'],
        'PEPPOL-EN16931-R042':['BR-DEC-02','BR-DEC-25'],
        'BR-CL-19':['BR-DEC-02'], 'BR-CL-20':['BR-DEC-06'], 'BR-CL-22':['BR-O-10'],
        'BR-CO-23':['BR-DEC-02'], 'BR-CO-24':['BR-DEC-06']
    }
    source_rules = [rule_id, *supplementary.get(rule_id, [])]
    for candidate_id in source_rules:
        if candidate_id not in rules or (base['folder'] == scenario['folder'] and candidate_id == rule_id):
            continue
        donor = rules[candidate_id]
        sides = [('local_positive',positive)]
        if rule_id in ('BR-DEC-13','BR-DEC-15','BR-O-01') and candidate_id == rule_id:
            sides.append(('local_negative',negative))
        for side, bucket in sides:
            for ref in donor[side]:
                if ref['expected_stage'] != 'schematron':
                    continue
                derivative = project_scenario_fixture(ref['path'],ref['sha256'],base['document_identifiers'][0],identity,cvd,rule_id if candidate_id!=rule_id else None)
                if derivative is None:
                    continue
                bucket.append({**derivative,'source_sha256':ref.get('source_sha256'),'expected_stage':'schematron',
                               'severity':ref['severity'],'seed_rule':candidate_id})

for profile in selection['profiles']:
 folder=profile['folder'];gap=json.loads(Path(profile['inventory_file']).read_text());native_dir=a.native/folder;native_file=native_dir/'manifest.json';native=json.loads(native_file.read_text()) if native_file.exists() else {'rules':[],'pairs':[]};native_rules={r['id']:r for r in native['rules']}
 expected_root={'invoice':'Invoice','creditnote':'CreditNote','cii':'CrossIndustryInvoice'}[profile['syntax']]
 identity=profile['document_identifier'];runtime_rules={}
 if profile['inventory_profile'].startswith('en16931-'):
  runtime_path=Path('docs/validation/inventories')/(profile['inventory_profile']+'-source-runtime-1.3.17.json')
  runtime_rules={r['id']:r for r in json.loads(runtime_path.read_text())['rule_ids']}
 proofs={}
 if profile['inventory_profile'].startswith('zugferd-'):
  proof_path=Path('tests/Conformance/generated')/profile['inventory_profile']/'rule-supplemental/manifest.json'
  if proof_path.exists():proofs={row['id']:row for row in json.loads(proof_path.read_text())['unreachableFailures']}
 shared=shared_groups.get(folder,[]);shared_rules=collections.defaultdict(list)
 for group in shared:
  if group['document_identifier']!=identity:raise ValueError('Shared candidate profile identity mismatch: '+folder)
  for item in group['rules']:
   if item['status']=='pair_materialized_unverified':shared_rules[item['id']].append(item)
 scenario=scenario_inventory(folder,selection['standard'])
 if scenario is not None and identity not in scenario['document_identifiers']:
  raise ValueError('Scenario inventory identity mismatch: '+folder)
 rows=[]
 for rule in (scenario['rules'] if scenario is not None else gap['rules']):
  id=rule['id'];positive=[];negative=[]
  # Standard-profile static documents must never be attributed to extension/CVD.
  if scenario is not None:
   for side,bucket in (('local_positive',positive),('local_negative',negative)):
    for ref in rule[side]:
     candidate=eligible_static({'path':ref['path'],'declared_sha256':ref['sha256'],'expected_severity':ref.get('severity'),'expected_stage':ref.get('expected_stage','schematron'),'source_sha256':ref.get('source_sha256')},expected_root)
     if candidate is not None:bucket.append(candidate)
  else:
   for field,items in (('positive',rule.get('local_full_positive',[])),('negative',rule.get('local_full_negative',[]))):
    for item in items:
     candidate=eligible_static(item,expected_root)
     if candidate is not None:(positive if field=='positive' else negative).append(candidate)
  # Scenario-specific UBL candidates are bound by the exact document identity,
  # including XRechnung extension/CVD; no standard-profile seed is reused.
  for shared_pair in ([] if scenario is not None else shared_rules.get(id,[])):
   for field,items in (('positive',positive),('negative',negative)):
    ref=shared_pair[field]
    candidate=eligible_static({'path':ref['path'],'declared_sha256':ref['sha256'],'expected_severity':ref.get('severity'),'expected_stage':ref.get('expected_stage','schematron'),'source_sha256':shared_pair['source_sha256']},expected_root)
    if candidate is not None:items.append(candidate)
  for pair in native_rules.get(id,{}).get('witnesses',[]):
   posname=pair['positive'];negname=pair['negative']
   if Path(posname).name!=posname or Path(negname).name!=negname:raise ValueError('Unsafe native pair path')
   pos=include(native_dir/posname,pair['positive_sha256']);neg=include(native_dir/negname,pair['negative_sha256'])
   if pos['syntax_root']!=expected_root or neg['syntax_root']!=expected_root:raise ValueError('Native pair has wrong syntax')
   pos.update({'kind':'native-candidate','source_sha256':pair['source_sha256'],'severity':None,'verified':False});neg.update({'kind':'native-candidate','source_sha256':pair['source_sha256'],'severity':pair['severity'],'verified':False});positive.append(pos);negative.append(neg)
  if selection['standard']=='xrechnung':
   positive.extend([{**case, **completed_xrechnung(case['sha256'], '-cvd-' in folder)} for case in positive])
   related_documents(scenario,identity,id,positive,negative)
  if selection['standard']=='xrechnung' and '-cvd-' in folder and id=='BR-CL-13':
   # Keep the CVD classification and mutate only a second UNCL7143 target.
   # Replay verifies both findings by location, not merely by rule ID.
   for candidate in list(positive):
    if candidate.get('kind')!='completed-xrechnung-context': continue
    tree=ET.fromstring((assets/(candidate['sha256']+'.xml')).read_bytes())
    nodes=[n for n in tree.iter() if n.tag in ('{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}ItemClassificationCode','{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}ClassCode')]
    valid=[n for n in nodes if n.get('listID')=='AA'];cvd=[n for n in nodes if n.get('listID')=='CVD']
    if len(valid)!=1 or len(cvd)!=1: continue
    valid[0].set('listID','INVALID-CVD-TEST')
    data=ET.tostring(tree,encoding='utf-8',xml_declaration=True);digest=sha(data);path=assets/(digest+'.xml')
    if not path.exists():path.write_bytes(data)
    negative.append({'path':'xml/'+digest+'.xml','sha256':digest,'syntax_root':expected_root,
      'kind':'cvd-separated-classification-negative','expected_stage':'schematron','severity':'information',
      'derived_from_sha256':candidate['sha256'],'source_sha256':candidate.get('source_sha256'),'verified':False})
  positive=list({(x['sha256'],x.get('severity')):x for x in positive}.values());negative=list({(x['sha256'],x.get('severity')):x for x in negative}.values())
  if folder=='zugferd-extended' and id=='BR-FXEXT-CII-DT-097a':
   conflict_dir=Path('tests/Conformance/generated/zugferd-extended/datetime-205-conflict');conflict=json.loads((conflict_dir/'manifest.json').read_text())
   for case in conflict['cases']:
    candidate=include(conflict_dir/case['path'],case['sha256']);candidate.update({'kind':'source-conflict-candidate','source_sha256':conflict['sourceSha256'],'severity':None if case['expectedSourceRuleOutcome']=='success' else 'error','verified':False})
    (positive if case['expectedSourceRuleOutcome']=='success' else negative).append(candidate)
  reachability=rule.get('reachability',{});scope=rule.get('applicability',{})
  if id in scenario_exclusions.get(folder,{}):
   exclusion=scenario_exclusions[folder][id];status=exclusion['status'];reason=exclusion['reason']+' Pinned SHA-256: '+', '.join(exclusion['source_sha256'])
  elif scenario is not None and (rule.get('witness_status') or rule.get('pair_status'))=='not_applicable_to_syntax':
   status='not_applicable_to_syntax';reason=rule['proof']['reason']
  elif scenario is None and scope.get('status')=='root_context_excludes_profile':status='not_applicable_to_syntax';reason=scope.get('reason')
  elif id in bounds_groups.get(folder,{}):status='unreachable_by_schema';reason=bounds_groups[folder][id]['reason']
  elif any(p['profile']==folder and p['rule']==id for p in ferd_basic_wl_proofs):
   proof=next(p for p in ferd_basic_wl_proofs if p['profile']==folder and p['rule']==id);status='unreachable_by_schema';reason=proof['reason']+' Runtime '+proof['runtimeSha256']+'; schema '+proof['schemaSha256']+'. Runtime proof required.'
  elif any(p['profile']==folder and p['rule']==id for p in ferd_tax_proofs):
   proof=next(p for p in ferd_tax_proofs if p['profile']==folder and p['rule']==id);status='unreachable_by_schema';reason=proof['reason']+' Runtime '+proof['runtimeSha256']+'; schema '+proof['schemaSha256']+'. Runtime proof required.'
  elif id in proofs:status='unreachable_as_source_failure';reason=proofs[id]['reason']+' Pinned stylesheet: '+proofs[id]['sourceSha256']
  elif reachability.get('status')=='unreachable_as_failure_in_source' and id in runtime_rules and runtime_rules[id].get('source') and runtime_rules[id].get('runtime') and all(x.get('constant_true') for x in runtime_rules[id]['source']) and all(x.get('constant_true') for x in runtime_rules[id]['runtime']):status='unreachable_as_source_failure';reason='The pinned release source and compiled assertion both record an unconditional true predicate; a negative assertion witness is not possible for this ID.'
  elif positive and any(n.get('severity') for n in negative):status='candidate_pair';reason='Targeted complete XML candidates exist; native and independent evidence remain required.'
  else:
   status='implementation_gap';reason='Missing positive candidate' if not positive and negative else 'Missing negative candidate or declared severity' if positive else 'Missing positive and negative candidates';all_missing+=1
  rows.append({'id':id,'status':status,'reason':reason,'positive':positive,'negative':negative,'source_inventory':profile['inventory_file']})
 if a.write_discovery_targets:
  pending=[row['id'] for row in rows if row['status']=='implementation_gap']
  (a.seeds/folder/'targets.json').write_text(json.dumps(pending,indent=2)+'\n')
 profiles.append({'profile':folder,'inventory_profile':profile['inventory_profile'],'syntax':profile['syntax'],'document_identifier':identity,'native_output_present':native_file.exists(),'rules':rows})
summary={'schema_version':1,'standard':selection['standard'],'status':'candidate-corpus-unverified','profiles':profiles,'implementation_gap_count':all_missing,'limitations':['Static and native-derived pairs are candidates, not proof of positive rule-context activation.','Native mutation observations do not replace independent reference comparison.','Context-dependent rules without candidates remain implementation gaps.']}
(a.output/'manifest.json').write_text(json.dumps(summary,indent=2)+'\n')
notices=a.output/'licenses'
notices.mkdir()
for path in ('LICENSE','NOTICE','tests/Conformance/THIRD-PARTY.md','tests/Conformance/licenses/LICENSE-EUPL-1.2.txt','resources/zugferd/2.5.2/NOTICE.md'):
 shutil.copyfile(path,notices/Path(path).name)
files=sorted(p for p in a.output.rglob('*') if p.is_file());(a.output/'SHA256SUMS').write_text(''.join(f'{sha(p.read_bytes())}  {p.relative_to(a.output).as_posix()}\n' for p in files))
print('Assembled',len(profiles),'profiles with',all_missing,'implementation gaps')
if a.require_complete and all_missing:raise SystemExit('Incomplete targeted rule corpus; inspect manifest implementation gaps')
