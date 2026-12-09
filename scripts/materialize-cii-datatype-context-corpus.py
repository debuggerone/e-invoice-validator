#!/usr/bin/env python3
"""Create conditional CII datatype witnesses from project-authored seeds; no validator executes."""
import copy,hashlib,importlib.util,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
spec=importlib.util.spec_from_file_location('cii_model',Path('scripts/materialize-cii-structural-corpus.py'));cii=importlib.util.module_from_spec(spec);spec.loader.exec_module(cii)
spec=importlib.util.spec_from_file_location('datatype_model',Path('scripts/materialize-datatype-rule-corpus.py'));datatype=importlib.util.module_from_spec(spec);spec.loader.exec_module(datatype)
R='{'+cii.NS['rsm']+'}';A='{'+cii.NS['ram']+'}';U='{'+cii.NS['udt']+'}'
plans=('CII-DT-015','CII-DT-018','CII-DT-021','CII-DT-022','CII-DT-024','CII-DT-027','CII-DT-033','CII-DT-037','CII-DT-041','CII-DT-052','CII-DT-054','CII-DT-058','CII-DT-059','CII-DT-068','CII-DT-072','CII-DT-097','CII-DT-098')
scenarios=[{'folder':'en16931-cii','profile':'en16931-cii','identity':'urn:cen.eu:en16931:2017'}]
for s in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
 if s['syntax']=='cii':scenarios.append({'folder':re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-'),'profile':'xrechnung-cii','identity':s['document_identifiers'][0],'overrides':{x['rule_id']:x['level'] for x in s['severity_overrides']}})
xml_dir=Path('tests/Conformance/generated/cii-datatype-context-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[]
for scenario in scenarios:
 profile=scenario['profile'];model=cii.schema_for(profile);attributes=datatype.attrs_for_cii(profile);source_path,source_data=cii.source_for(profile);available={r['id']:r for r in cii.source_rules(source_data) if r['id'] in plans};seed_path=Path('tests/fixtures/en16931-cii/reference-candidate.xml') if profile=='en16931-cii' else Path('tests/Conformance/generated/xrechnung-cii/baseline.xml');seed=ET.fromstring(seed_path.read_bytes());seed.find('./'+R+'ExchangedDocumentContext/'+A+'GuidelineSpecifiedDocumentContextParameter/'+A+'ID').text=scenario['identity'];rows=[]
 def ensure(root,tags):return model.ensure(root,tuple(tags))
 def add(root,parent,tag,text=None):
  typ=model.type_for(root,parent);node,t=model.insert(parent,typ,tag);model.fill(node,t)
  if text is not None:node.text=text
  return node
 for rid in plans:
  if rid not in available:rows.append({'id':rid,'status':'not_materialized','reason':'target absent from selected source'});continue
  rule=available[rid]
  try:
   positive=copy.deepcopy(seed)
   if rid in ('CII-DT-015','CII-DT-018','CII-DT-021','CII-DT-022','CII-DT-024'):
    # Header AdditionalReferencedDocument is shadowed by a higher-priority
    # template. Use the same generic rule on an unshadowed invoice reference.
    ref=ensure(positive,[R+'SupplyChainTradeTransaction',A+'ApplicableHeaderTradeSettlement',A+'InvoiceReferencedDocument'])
    if ref.find(A+'IssuerAssignedID') is None:add(positive,ref,A+'IssuerAssignedID','REFERENCE-1')
    index=next(i for i,n in enumerate(positive.iter()) if n is ref);negative=copy.deepcopy(positive);badref=list(negative.iter())[index]
    field={'CII-DT-015':'URIID','CII-DT-018':'TypeCode','CII-DT-021':'Name','CII-DT-022':'AttachmentBinaryObject','CII-DT-024':'ReferenceTypeCode'}[rid]
    node=add(negative,badref,A+field,'U3ludGhldGlj' if field=='AttachmentBinaryObject' else '999' if field=='TypeCode' else 'SYNTHETIC')
    if field=='AttachmentBinaryObject':
     typ=model.type_for(negative,node)
     if attributes.allowed(typ,'mimeCode'):node.set('mimeCode','application/pdf')
     if attributes.allowed(typ,'filename'):node.set('filename','synthetic.pdf')
   elif rid=='CII-DT-027':
    positive_ref=ensure(positive,[R+'SupplyChainTradeTransaction',A+'ApplicableHeaderTradeSettlement',A+'InvoiceReferencedDocument'])
    if positive_ref.find(A+'IssuerAssignedID') is None:add(positive,positive_ref,A+'IssuerAssignedID','REFERENCE-1')
    typ=model.type_for(positive,positive_ref);date,_=model.insert(positive_ref,typ,A+'FormattedIssueDateTime');ET.SubElement(date,'{'+cii.NS['qdt']+'}DateTimeString',{'format':'102'}).text='20260101'
    negative=copy.deepcopy(seed);ref=ensure(negative,[R+'SupplyChainTradeTransaction',A+'ApplicableHeaderTradeAgreement',A+'ContractReferencedDocument']);typ=model.type_for(negative,ref);date,_=model.insert(ref,typ,A+'FormattedIssueDateTime');ET.SubElement(date,'{'+cii.NS['qdt']+'}DateTimeString',{'format':'102'}).text='20260101'
   elif rid=='CII-DT-033':
    price=positive.find('./'+R+'SupplyChainTradeTransaction/'+A+'IncludedSupplyChainTradeLineItem/'+A+'SpecifiedLineTradeAgreement/'+A+'NetPriceProductTradePrice');basis=price.find(A+'BasisQuantity')
    if basis is None:basis=add(positive,price,A+'BasisQuantity','1')
    basis.set('unitCode','C62');negative=copy.deepcopy(positive);negative.find('./'+R+'SupplyChainTradeTransaction/'+A+'IncludedSupplyChainTradeLineItem/'+A+'SpecifiedLineTradeDelivery/'+A+'BilledQuantity').attrib.pop('unitCode',None)
   elif rid in ('CII-DT-037','CII-DT-041','CII-DT-054','CII-DT-058','CII-DT-059'):
    tax=positive.find('./'+R+'SupplyChainTradeTransaction/'+A+'IncludedSupplyChainTradeLineItem/'+A+'SpecifiedLineTradeSettlement/'+A+'ApplicableTradeTax');field={'CII-DT-037':'TypeCode','CII-DT-041':'BasisAmount','CII-DT-054':'TaxPointDate','CII-DT-058':'DueDateTypeCode','CII-DT-059':'RateApplicablePercent'}[rid];target=tax.find(A+field)
    if rid in ('CII-DT-041','CII-DT-054','CII-DT-058') and target is not None:raise ValueError('seed already has prohibited line-tax field')
    if rid in ('CII-DT-037','CII-DT-059') and target is None:raise ValueError('required tax context field missing')
    tax_index=next(i for i,n in enumerate(positive.iter()) if n is tax);target_index=next((i for i,n in enumerate(positive.iter()) if n is target),None);negative=copy.deepcopy(positive);tax_negative=list(negative.iter())[tax_index]
    if rid=='CII-DT-037':list(negative.iter())[target_index].text='GST'
    elif rid=='CII-DT-059':
     if not attributes.allowed(model.type_for(positive,target),'format'):raise ValueError('format attribute absent from selected XSD type')
     list(negative.iter())[target_index].set('format','SYNTHETIC')
    else:
     typ=model.type_for(negative,tax_negative);node,t=model.insert(tax_negative,typ,A+field);model.fill(node,t)
   elif rid in ('CII-DT-052','CII-DT-098'):
    tax=ensure(positive,[R+'SupplyChainTradeTransaction',A+'ApplicableHeaderTradeSettlement',A+'SpecifiedTradeAllowanceCharge',A+'CategoryTradeTax']);field='ExemptionReasonCode' if rid=='CII-DT-052' else 'ExemptionReason'
    if tax.find(A+field) is not None:raise ValueError('seed already has prohibited reason')
    index=next(i for i,n in enumerate(positive.iter()) if n is tax);negative=copy.deepcopy(positive);node=list(negative.iter())[index];typ=model.type_for(negative,node);child,t=model.insert(node,typ,A+field);model.fill(child,t)
   elif rid in ('CII-DT-068','CII-DT-072'):
    with zipfile.ZipFile('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip') as z:schema=ET.fromstring(z.read('resources/cii/16b/xsd/CrossIndustryInvoice_UnqualifiedDataType_100pD16B.xsd'))
    X='{http://www.w3.org/2001/XMLSchema}';date=next(x for x in schema.findall(X+'complexType') if x.get('name')=='DateTimeType');choice=date.find(X+'choice')
    if choice is None or not any(x.get('name')=='DateTime' for x in choice.findall(X+'element')):raise ValueError('selected XSD lacks DateTime choice')
    period=ensure(positive,[R+'SupplyChainTradeTransaction',A+'ApplicableHeaderTradeSettlement',A+'BillingSpecifiedPeriod']);field='StartDateTime' if rid=='CII-DT-068' else 'EndDateTime';dt=period.find(A+field)
    if dt is None:dt=add(positive,period,A+field)
    index=next(i for i,n in enumerate(positive.iter()) if n is dt);negative=copy.deepcopy(positive);node=list(negative.iter())[index]
    for child in list(node):node.remove(child)
    ET.SubElement(node,U+'DateTime').text='2026-01-01T00:00:00'
   elif rid=='CII-DT-097':
    dates=[n for n in positive.iter(U+'DateTimeString') if n.get('format')=='102']
    if not dates:raise ValueError('format-102 date context missing')
    index=next(i for i,n in enumerate(positive.iter()) if n is dates[0]);negative=copy.deepcopy(positive);list(negative.iter())[index].text='20261340'
   else:raise ValueError('unsupported explicit rule')
   p=ET.tostring(positive,encoding='utf-8',xml_declaration=True);n=ET.tostring(negative,encoding='utf-8',xml_declaration=True)
  except (ValueError,TypeError,KeyError,AttributeError,StopIteration,IndexError) as error:rows.append({'id':rid,'status':'not_materialized','reason':str(error)});continue
  ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);severity=scenario.get('overrides',{}).get(rid,'warning' if rule['severity']=='warning' else 'error').replace('fatal','error')
  rows.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(source_data),'context_sha256':sha(rule['context'].encode()),'predicate_sha256':sha(rule['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity},'qualification':'Synthetic full document with selected CII datatype condition and XSD-ordered context; other diagnostics, schema validity and outcome require #81 replay.'})
 results.append({'profile':scenario['folder'],'inventory_profile':profile,'document_identifier':scenario['identity'],'schema_assets':model.asset_hashes,'rules':rows})
Path('docs/validation/inventories/cii-datatype-context-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')
