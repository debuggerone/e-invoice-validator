#!/usr/bin/env python3
"""Create source-rule candidates whose negative attribute is rejected by XSD.

The XSD/type provenance is recorded; CI must separately confirm schema stop
and direct rule output. No validator or test executes here.
"""
import copy,hashlib,importlib.util,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();S='{http://purl.oclc.org/dsdl/schematron}'
spec=importlib.util.spec_from_file_location('cii_model',Path('scripts/materialize-cii-structural-corpus.py'));cii=importlib.util.module_from_spec(spec);spec.loader.exec_module(cii)
spec=importlib.util.spec_from_file_location('datatype_model',Path('scripts/materialize-datatype-rule-corpus.py'));datatype=importlib.util.module_from_spec(spec);spec.loader.exec_module(datatype)
spec=importlib.util.spec_from_file_location('ubl_seed',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)
R='{'+cii.NS['rsm']+'}';A='{'+cii.NS['ram']+'}'
scenarios=[]
for kind in ('invoice','creditnote'):
 scenarios.append({'folder':'en16931-ubl-'+kind,'profile':'en16931-ubl-'+kind,'syntax':'ubl','kind':kind,'identity':'urn:cen.eu:en16931:2017','version':'1.3.17'})
 scenarios.append({'folder':'peppol-bis-billing-'+kind,'profile':'peppol-bis-billing','syntax':'ubl','kind':kind,'identity':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','version':'3.0.22'})
scenarios.append({'folder':'en16931-cii','profile':'en16931-cii','syntax':'cii','identity':'urn:cen.eu:en16931:2017','version':'1.3.17'})
for s in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
 kind=s['syntax'];syntax='cii' if kind=='cii' else 'ubl';folder=re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-');scenarios.append({'folder':folder,'profile':'xrechnung-'+kind,'syntax':syntax,'kind':'creditnote' if kind=='ubl-creditnote' else 'invoice','identity':s['document_identifiers'][0],'version':'1.3.16','overrides':{x['rule_id']:x['level'] for x in s['severity_overrides']}})
xml_dir=Path('tests/Conformance/generated/datatype-xsd-first-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[]
for scenario in scenarios:
 profile=scenario['profile'];syntax=scenario['syntax'];version=scenario['version'];overrides=scenario.get('overrides',{})
 if syntax=='cii':
  model=cii.schema_for(profile);attrs=datatype.attrs_for_cii(profile);source_path,source_data=cii.source_for(profile);seed_path=Path('tests/fixtures/en16931-cii/reference-candidate.xml') if profile=='en16931-cii' else Path('tests/Conformance/generated/xrechnung-cii/baseline.xml');seed=ET.fromstring(seed_path.read_bytes());seed.find('./'+R+'ExchangedDocumentContext/'+A+'GuidelineSpecifiedDocumentContextParameter/'+A+'ID').text=scenario['identity'];target=seed;target_type=model.roots[seed.tag];plans=[('CII-DT-013','languageID'),('CII-DT-014','languageLocaleID')]
 else:
  attrs=datatype.ubl_attrs
  if profile=='peppol-bis-billing':source_path='rules/sch/CEN-EN16931-UBL.sch';source_data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes()
  else:
   source_path='schematron/preprocessed/EN16931-UBL-validation-preprocessed.sch'
   with zipfile.ZipFile(f'var/upstream/cen/en16931-ubl-{version}.zip') as z:source_data=z.read(source_path)
  seed=ubl.seed(scenario['kind']);seed.find(ubl.q(ubl.B,'CustomizationID')).text=scenario['identity'];seed.find(ubl.q(ubl.B,'ProfileID')).text='urn:cen.eu:en16931:2017' if profile.startswith('en16931') else 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0';target=seed.find('.//'+ubl.q(ubl.B,'InvoicedQuantity' if scenario['kind']=='invoice' else 'CreditedQuantity'));target_type=attrs.elements.get(target.tag);plans=[('UBL-DT-13','unitCodeListIdentifier'),('UBL-DT-14','unitCodeListAgencyIdentifier')]
 rules={}
 for rule in ET.fromstring(source_data).iter(S+'rule'):
  for n in rule.findall(S+'assert'):
   if n.get('id') in {p[0] for p in plans}:rules[n.get('id')]={'id':n.get('id'),'context':rule.get('context',''),'test':n.get('test',''),'severity':n.get('flag') or n.get('role') or 'fatal'}
 entries=[]
 for rid,attribute in plans:
  row=rules.get(rid)
  if not row:entries.append({'id':rid,'status':'not_materialized','reason':'target absent from selected rule source'});continue
  if attrs.allowed(target_type,attribute):entries.append({'id':rid,'status':'not_materialized','reason':'the target attribute is allowed by the selected XSD type; schema-stop proof is not applicable'});continue
  positive=copy.deepcopy(seed);index=next(i for i,n in enumerate(seed.iter()) if n is target);negative=copy.deepcopy(seed);list(negative.iter())[index].set(attribute,'SYNTHETIC');p=ET.tostring(positive,encoding='utf-8',xml_declaration=True);n=ET.tostring(negative,encoding='utf-8',xml_declaration=True);ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);severity=overrides.get(rid,'warning' if row['severity']=='warning' else 'error').replace('fatal','error')
  entries.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(source_data),'context_sha256':sha(row['context'].encode()),'predicate_sha256':sha(row['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity,'expected_stage':'xsd'},'qualification':'Pinned selected XSD type does not declare this attribute. CI must demonstrate XSD stop and separately execute the target rule against the same project-owned document.'})
 results.append({'profile':scenario['folder'],'inventory_profile':profile,'document_identifier':scenario['identity'],'schema_assets':attrs.hashes,'rules':entries})
Path('docs/validation/inventories/datatype-xsd-first-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')
