#!/usr/bin/env python3
"""Bind existing synthetic CEN business pairs to concrete KoSIT/Peppol scenarios.

Source and compiled rule predicates require replay; XML is not validated here.
"""
import collections,copy,hashlib,importlib.util,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET

def load(name,path):
 s=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(s);s.loader.exec_module(m);return m
b=load('b','scripts/materialize-business-tax-witnesses.py'); d=load('d','scripts/materialize-remaining-decimal-witnesses.py')
INV=Path('docs/validation/inventories');GEN=Path('tests/Conformance/generated');OUT=GEN/'scenario-business-corpus'/'xml';OUT.mkdir(parents=True,exist_ok=True)
SCH='{http://purl.oclc.org/dsdl/schematron}'; C='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';RSM='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}';RAM='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
sha=lambda x:hashlib.sha256(x).hexdigest()
def source(version,syntax):
 archive=Path('var/upstream/cen/en16931-'+syntax+'-'+version+'.zip');name='schematron/preprocessed/EN16931-'+syntax.upper()+'-validation-preprocessed.sch'
 with zipfile.ZipFile(archive) as z: data=z.read(name)
 return name,data

def assertions(data):
 result=collections.defaultdict(list)
 for r in ET.fromstring(data).iter(SCH+'rule'):
  for x in r.findall(SCH+'assert'):
   if x.get('id','').startswith('BR-'): result[x.get('id')].append({'context':r.get('context',''),'test':x.get('test',''),'severity':x.get('flag') or x.get('role') or 'fatal'})
 return result

def bind(path,identity,kind):
 return bind_document(ET.fromstring(Path(path).read_bytes()),identity,kind)

def bind_document(doc,identity,kind):
 field=doc.find(C+'CustomizationID') if kind!='cii' else doc.find(RSM+'ExchangedDocumentContext/'+RAM+'GuidelineSpecifiedDocumentContextParameter/'+RAM+'ID')
 if field is None:raise ValueError('Missing document profile identifier: '+str(path))
 field.text=identity
 if kind!='cii':
  process=doc.find(C+'ProfileID')
  if process is not None:process.text='urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'
 data=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(data);(OUT/(digest+'.xml')).write_bytes(data);return {'path':str(OUT/(digest+'.xml')),'sha256':digest}

def pair_seeds(profile):
 out=collections.defaultdict(dict)
 for corpus in ('rule-complex','rule-direct'):
  root=GEN/profile/corpus;manifest=root/'manifest.json'
  if not manifest.exists():continue
  for row in json.loads(manifest.read_text())['cases']:
   rule=row.get('expectedRule','');outcome=row.get('expectedRuleOutcome')
   if rule.startswith('BR-') and outcome in ('success','error') and outcome not in out[rule]:out[rule][outcome]={'path':str(root/row['path']),'expected_stage':row.get('expectedStage','schematron')}
 return {key:value for key,value in out.items() if set(value)=={'success','error'}}

scenarios=[]
for s in json.loads((INV/'xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
 kind='cii' if s['syntax']=='cii' else 'creditnote' if s['syntax']=='ubl-creditnote' else 'invoice';scenarios.append({'profile':re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-'),'family':'xrechnung','kind':kind,'identity':s['document_identifiers'][0], 'overrides':{x['rule_id']:x['level'] for x in s['severity_overrides']},'inventory':s['standard_inventory']})
for kind in ('invoice','creditnote'):
 scenarios.append({'profile':'peppol-bis-billing-'+kind,'family':'peppol','kind':kind,'identity':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','overrides':{},'inventory':'peppol-bis-billing-3.0.22.json'})
shared=json.loads((INV/'business-field-static-candidates.json').read_text());shared_by_profile={x['profile']:x for x in shared['profiles']};results=[]
for scenario in scenarios:
 kind=scenario['kind'];syntax='cii' if kind=='cii' else 'ubl';origin_path,origin_data=source('1.3.17',syntax);origin=assertions(origin_data)
 if scenario['family']=='peppol':target_path='rules/sch/CEN-EN16931-UBL.sch';target_data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes()
 else:target_path,target_data=source('1.3.16',syntax)
 target=assertions(target_data);runtime=json.loads((INV/scenario['inventory']).read_text());runtime_rows=runtime.get('cen_rule_ids',runtime.get('rule_ids',[]));runtime_by_id={x['id']:x for x in runtime_rows};standard_profile='en16931-cii' if kind=='cii' else 'en16931-ubl-'+kind;xprofile='xrechnung-cii' if kind=='cii' else 'xrechnung-ubl-'+kind;seed_options=[(pair_seeds(standard_profile),origin,origin_data),(pair_seeds(xprofile),assertions(source('1.3.16',syntax)[1]),source('1.3.16',syntax)[1])];entries=[]
 existing={x['id']:x for x in shared_by_profile.get(scenario['profile'],{}).get('rules',[]) if x.get('status')=='pair_materialized_unverified'}
 for rid,asserts in sorted(target.items()):
  if rid.startswith(('BR-CL-','BR-CO-05','BR-CO-06','BR-CO-07','BR-CO-08')):continue
  if rid in existing:entries.append(existing[rid]);continue
  if rid in ('BR-B-01','BR-B-02'):
   base=ET.parse(GEN/standard_profile/'rule-complex'/'BR-S-09-success.xml').getroot();R=RAM;A='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
   if kind=='cii':
    for country in base.iter(R+'CountryID'):country.text='IT'
    for category in base.iter(R+'CategoryCode'):category.text='B'
   else:
    for country in base.findall('.//'+A+'Country/'+C+'IdentificationCode'):country.text='IT'
    for tag in ('TaxCategory','ClassifiedTaxCategory'):
     for category in base.iter(A+tag):
      code=category.find(C+'ID')
      if code is not None:code.text='B'
   bad=copy.deepcopy(base)
   if rid=='BR-B-01':
    country=next(bad.iter(R+'CountryID')) if kind=='cii' else bad.find('.//'+A+'Country/'+C+'IdentificationCode');country.text='DE'
   elif kind=='cii':
    settle=bad.find(RSM+'SupplyChainTradeTransaction/'+R+'ApplicableHeaderTradeSettlement');tax=copy.deepcopy(settle.find(R+'ApplicableTradeTax'));tax.find(R+'CategoryCode').text='S';tax.find(R+'BasisAmount').text='0.00';tax.find(R+'CalculatedAmount').text='0.00';settle.insert(list(settle).index(settle.find(R+'ApplicableTradeTax'))+1,tax)
   else:
    total=bad.find(A+'TaxTotal');tax=copy.deepcopy(total.find(A+'TaxSubtotal'));tax.find(A+'TaxCategory/'+C+'ID').text='S';tax.find(C+'TaxableAmount').text='0.00';tax.find(C+'TaxAmount').text='0.00';total.append(tax)
   positive=bind_document(base,scenario['identity'],kind);negative=bind_document(bad,scenario['identity'],kind);positive['expected_stage']='schematron';negative.update({'severity':(scenario['overrides'].get(rid) or asserts[0]['severity']).replace('fatal','error'),'expected_stage':'schematron'})
   entries.append({'id':rid,'status':'pair_materialized_unverified','source_path':target_path,'source_sha256':sha(target_data),'positive':positive,'negative':negative,'qualification':'Split-payment category B is active; the negative changes the country or introduces a standard-rate tax category. Full validity and outcome require replay.'});continue
  seed=None;matching_data=None;found=False
  for option,upstream_rules,option_data in seed_options:
   if rid not in option:continue
   found=True
   if any(re.sub(r'\s+','',a['test'])==re.sub(r'\s+','',z['test']) and re.sub(r'\s+','',a['context'])==re.sub(r'\s+','',z['context']) for a in asserts for z in upstream_rules.get(rid,[])):
    seed=option[rid];matching_data=option_data;break
  same=seed is not None
  if not seed or not same:
   entries.append({'id':rid,'status':'not_materialized','source_path':target_path,'source_sha256':sha(target_data),
                   'reason':'No complete source candidate pair is available.' if not found else 'Pinned scenario assertion or context differs from candidate sources; manual adaptation is required.'})
   continue
  positive=bind(seed['success']['path'],scenario['identity'],kind);negative=bind(seed['error']['path'],scenario['identity'],kind)
  severity=(scenario['overrides'].get(rid) or asserts[0]['severity']).replace('fatal','error');negative.update({'severity':severity,'expected_stage':seed['error']['expected_stage']});positive['expected_stage']=seed['success']['expected_stage']
  entries.append({'id':rid,'status':'pair_materialized_unverified','source_path':target_path,'source_sha256':sha(target_data),'source_seed_sha256':sha(matching_data),'positive':positive,'negative':negative,'qualification':'Scenario identifier and process are bound explicitly; source assertion matches the seed assertion. Outcome and full profile validity require replay.'})
 for number in ('05','06','07','08'):
  rid='BR-CO-'+number;items=target.get(rid,[])
  if not items or not all(re.sub(r'\s+','',x['test']) in ('true()','(true())') for x in items):continue
  info=runtime_by_id.get(rid,{});rt=info.get('runtime',[]);runtime_true=bool(rt) and all(x.get('constant_true') for x in rt)
  # The source rule is true regardless of data. No negative result is claimed.
  base_profile='en16931-cii' if kind=='cii' else 'en16931-ubl-'+kind
  seed=ET.parse(GEN/base_profile/'rule-complex'/'BR-S-09-success.xml').getroot()
  document=b.adjustment_case(seed,syntax,number=='06','success') if number in ('05','06') else d.construct(seed,syntax,'24' if number=='07' else '27','success')
  positive=bind_document(document,scenario['identity'],kind);positive['expected_stage']='schematron'
  entries.append({'id':rid,'status':'negative_unreachable_source','source_path':target_path,'source_sha256':sha(target_data),'source_test':'true()','runtime_constant_true':runtime_true,'positive':positive,'reason':'The source assertion is unconditional true; a negative source-rule witness does not exist.'})
 results.append({'profile':scenario['profile'],'inventory_profile':('peppol-bis-billing' if scenario['family']=='peppol' else 'xrechnung-'+('cii' if kind=='cii' else 'ubl-'+kind)),'family':scenario['family'],'document_identifier':scenario['identity'],'rules':entries})
(INV/'scenario-business-static-candidates.json').write_text(json.dumps({'schema_version':1,'qualification':'Scenario-bound synthetic candidates and source-level unreachable proofs; no schema or rule execution.', 'profiles':results},indent=2)+'\n')
