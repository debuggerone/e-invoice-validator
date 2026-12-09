"""Read scenario-bound static witness metadata without executing XML validators."""
import collections, json
from functools import lru_cache
from pathlib import Path
from xml.etree import ElementTree as ET

INV=Path('docs/validation/inventories')
GEN=Path('tests/Conformance/generated')
CBC='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
RSM='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
RAM='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
SHARED=('business-field-static-candidates.json','scenario-business-static-candidates.json','ubl-cr-static-candidates.json','ubl-sr-static-candidates.json','ubl-sr-context-static-candidates.json','ubl-sr-single-name-variants.json','ubl-decimal-selector-probes.json','peppol-national-static-candidates.json','peppol-replay-repairs.json','cii-structural-static-candidates.json','cii-cardinality-static-candidates.json','cii-datatype-context-static-candidates.json','datatype-static-candidates.json','datatype-xsd-first-static-candidates.json')

@lru_cache(maxsize=None)
def json_file(path):return json.loads(Path(path).read_text())

@lru_cache(maxsize=None)
def document_metadata(path):
 p=Path(path)
 if not p.is_file() or p.is_symlink():return None
 try:root=ET.fromstring(p.read_bytes())
 except (ET.ParseError,OSError):return None
 kind={RSM+'CrossIndustryInvoice':'CrossIndustryInvoice',
       '{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice':'Invoice',
       '{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote':'CreditNote'}.get(root.tag)
 if kind is None:return None
 if kind=='CrossIndustryInvoice':
  identity=root.find(RSM+'ExchangedDocumentContext/'+RAM+'GuidelineSpecifiedDocumentContextParameter/'+RAM+'ID'); process=None
 else:
  identity=root.find(CBC+'CustomizationID');node=root.find(CBC+'ProfileID');process=node.text if node is not None else None
 return kind,identity.text if identity is not None else None,process

@lru_cache(maxsize=None)
def cii_guideline_counts(path):
 try:root=ET.fromstring(Path(path).read_bytes())
 except (OSError,ET.ParseError):return None
 context=root.find(RSM+'ExchangedDocumentContext')
 if context is None:return None
 parameters=context.findall(RAM+'GuidelineSpecifiedDocumentContextParameter')
 return len(parameters),sum(len(x.findall(RAM+'ID')) for x in parameters)

@lru_cache(maxsize=None)
def nl_creditnote_context(path):
 try:root=ET.fromstring(Path(path).read_bytes())
 except (OSError,ET.ParseError):return False
 cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
 country=root.find(cac+'AccountingSupplierParty/'+cac+'Party/'+cac+'PostalAddress/'+cac+'Country/'+CBC+'IdentificationCode')
 return country is not None and (country.text or '').strip().upper()=='NL' and next(root.iter(CBC+'CreditNoteTypeCode'),None) is not None


def static_witnesses(folder,identity,kind,inventory_profile,processes=(),overrides=None,legacy_gap=None):
 expected={'invoice':'Invoice','creditnote':'CreditNote','cii':'CrossIndustryInvoice'}[kind]
 overrides=overrides or {}
 pairs=collections.defaultdict(lambda:{'positive':{},'negative':{}})
 def add(rule,outcome,ref,manifest,source_sha=None,explicit_scenario=False):
  if outcome not in ('positive','negative') or not ref.get('path') or not ref.get('sha256'):return
  path=Path(ref['path'])
  if path.is_absolute() or '..' in path.parts or not path.is_relative_to(Path('tests')):return
  metadata=document_metadata(str(path))
  severity=ref.get('severity'); stage=ref.get('expected_stage','schematron')
  if metadata is None or metadata[0]!=expected:return
  if rule=='NL-R-001' and folder.startswith('peppol-bis-billing-') and not nl_creditnote_context(str(path)):return
  # Selector exceptions are allowed only for a scenario-bound negative whose
  # exact mutated field and value match the named rule's materializer.
  profile_negative=explicit_scenario and outcome=='negative' and stage=='profile'
  identity_mutation=False;process_mutation=False
  if profile_negative:
   if rule=='BR-01':identity_mutation=not metadata[1]
   elif rule=='CII-SR-009' and kind=='cii':identity_mutation=cii_guideline_counts(str(path))==(0,0)
   elif rule=='CII-SR-010' and kind=='cii':identity_mutation=cii_guideline_counts(str(path))==(1,0)
   elif rule=='PEPPOL-EN16931-R004' and folder.startswith('peppol-bis-billing-'):identity_mutation=metadata[1]==identity+'::bad'
   elif rule=='BR-DE-21' and folder.startswith('en16931-xrechnung-'):identity_mutation=metadata[1]==identity+'#invalid'
   elif rule=='PEPPOL-EN16931-R001' and folder.startswith('peppol-bis-billing-'):process_mutation=metadata[2] is None
   elif rule=='PEPPOL-EN16931-R007' and folder.startswith('peppol-bis-billing-'):process_mutation=metadata[2]=='urn:unknown:process'
  if metadata[1]!=identity and not identity_mutation:return
  if processes and metadata[2] not in processes and not process_mutation:return
  if outcome=='negative' and not severity:return
  if outcome=='negative' and rule in overrides and severity!=overrides[rule]:return
  key=(ref['sha256'],stage,severity)
  pairs[rule][outcome].setdefault(key,{'manifest':str(manifest),'path':str(path),'sha256':ref['sha256'],'expected_stage':stage,'severity':severity,'source_sha256':source_sha,'verified':False})
 for name in SHARED:
  manifest=INV/name
  if not manifest.exists():continue
  for group in json_file(str(manifest)).get('profiles',[]):
   if group.get('profile')!=folder or group.get('document_identifier')!=identity:continue
   for row in group.get('rules',[]):
    if row.get('status')!='pair_materialized_unverified':continue
    for outcome in ('positive','negative'):
     add(row['id'],outcome,row.get(outcome,{}),manifest,row.get('source_sha256'),explicit_scenario=True)
 # Legacy files are eligible only after inspecting the actual root, profile and,
 # for Peppol, process ID. This also covers scenario-specific KoSIT manifests.
 root=GEN/inventory_profile
 for corpus in ('rule-direct','rule-complex','rule-presence','vefa-adapted','codelist-static','rule-structure','rule-supplemental','rule-kosit'):
  manifest=root/corpus/'manifest.json'
  if not manifest.exists():continue
  for case in json_file(str(manifest)).get('cases',[]):
   outcome=case.get('expectedRuleOutcome');rule=case.get('expectedRule'); name=case.get('path')
   if not rule or outcome not in ('success','error') or not name or Path(name).name!=name:continue
   declared=case.get('expectedSpecificationId')
   if declared is not None and declared!=identity:continue
   ref={'path':str(manifest.parent/name),'sha256':case.get('sha256'),'severity':case.get('expectedSeverity'),'expected_stage':case.get('expectedStage','schematron')}
   add(rule,'positive' if outcome=='success' else 'negative',ref,manifest,case.get('sourceSha256') or case.get('sourceRuntimeSha256') or case.get('sourceRuleSha256'),explicit_scenario=corpus=='rule-kosit' and declared==identity)
 if legacy_gap is not None:
  for row in legacy_gap.get('rules',[]):
   for outcome,field in (('positive','local_full_positive'),('negative','local_full_negative')):
    for candidate in row.get(field,[]):
     ref={'path':candidate.get('path'),'sha256':candidate.get('declared_sha256'),'severity':candidate.get('expected_severity'),'expected_stage':candidate.get('expected_stage','schematron')}
     add(row['id'],outcome,ref,INV/(inventory_profile+'-rule-gaps.json'),candidate.get('source_sha256'))
 return pairs


def scenario_proofs(folder,identity):
 exclusions_path=INV/'scenario-rule-exclusions.json'; exclusions=json_file(str(exclusions_path)).get(folder,{}) if exclusions_path.exists() else {}
 bounds_path=INV/'ubl-sr-xsd-bounds.json';bounds={}
 if bounds_path.exists():
  for group in json_file(str(bounds_path)).get('profiles',[]):
   if group.get('profile')==folder and group.get('document_identifier')==identity:
    bounds={x['id']:x for x in group.get('proofs',[])};break
 return exclusions,bounds


def summarize(rule_id,pairs,exclusions,bounds,selected=True):
 p=pairs.get(rule_id,{});positive=list(p.get('positive',{}).values());negative=list(p.get('negative',{}).values())
 # Proofs are scenario-scoped and override a nominal candidate pair: a schema- or
 # profile-inactive negative must not be presented as a verified rule failure.
 if rule_id in exclusions:status=exclusions[rule_id]['status'];proof={'manifest':str(INV/'scenario-rule-exclusions.json'),**exclusions[rule_id]}
 elif selected is False:status='not_applicable_to_syntax';proof={'reason':'All source applicability branches exclude this syntax.'}
 elif rule_id in bounds:status=bounds[rule_id]['status'];proof={'manifest':str(INV/'ubl-sr-xsd-bounds.json'),**bounds[rule_id]}
 elif positive and negative:status='pair_declared_unverified';proof=None
 else:status='not_fully_declared';proof=None
 return {'status':status,'positive':positive,'negative':negative,'proof':proof}
