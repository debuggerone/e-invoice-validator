#!/usr/bin/env python3
"""Create independent full-document tax and arithmetic rule candidates.

All documents are static hypotheses; this generator runs no schema, rule or test.
"""
import copy,hashlib,importlib.util,json
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
spec=importlib.util.spec_from_file_location('synthetic_ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)
RAM='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';RSM='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}';CBC='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';CAC='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
profiles=[('en16931-ubl-invoice','ubl','invoice'),('en16931-ubl-creditnote','ubl','creditnote'),('en16931-cii','cii',None),('xrechnung-ubl-invoice','ubl','invoice'),('xrechnung-ubl-creditnote','ubl','creditnote'),('xrechnung-cii','cii',None),('zugferd-basic-wl','cii',None),('zugferd-basic','cii',None),('zugferd-comfort','cii',None),('zugferd-extended','cii',None)]
ids=('BR-CO-10','BR-CO-15','BR-CO-16','BR-CO-17','BR-S-08','BR-S-09')
for profile,syntax,kind in profiles:
 inv=Path('docs/validation/inventories');source_file=next(inv.glob(profile+'-source-runtime-*.json'));source=json.loads(source_file.read_text())
 rows=source.get('rule_ids',source.get('cen_rule_ids',[]));by_id={r['id']:r for r in rows};overrides={}
 if profile.startswith('xrechnung'):
  rows+=source['xrechnung_rule_ids'];by_id={r['id']:r for r in rows};overrides={x['rule_id']:x['level'] for x in source['scenario']['report_level_overrides']}
 if syntax=='ubl':
  base=ubl.seed(kind)
  if profile.startswith('xrechnung'):base.find(CBC+'CustomizationID').text='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0'
  seed_desc='project-authored UBL seed from materialize-peppol-codelist-documents.py'
 else:
  seed_path=Path('tests/Conformance/generated')/profile/('baseline.xml' if profile.startswith('xrechnung') else 'positive.xml') if profile.startswith(('xrechnung','zugferd')) else Path('tests/fixtures/en16931-cii/reference-candidate.xml')
  base=ET.parse(seed_path).getroot();seed_desc=str(seed_path)
  if profile=='zugferd-basic-wl':
   settle=base.find('./'+RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeSettlement');tax=ET.Element(RAM+'ApplicableTradeTax')
   for name,val in [('CalculatedAmount','19.00'),('TypeCode','VAT'),('BasisAmount','100.00'),('CategoryCode','S'),('RateApplicablePercent','19')]:ET.SubElement(tax,RAM+name).text=val
   monetary=settle.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation');settle.insert(list(settle).index(monetary),tax)
 root=Path('tests/Conformance/generated')/profile/'rule-complex';root.mkdir(parents=True,exist_ok=True);cases=[];gaps=[]
 for rid in ids:
  target_id=({'BR-CO-10':'BR-FXEXT-CO-10','BR-CO-15':'BR-FXEXT-CO-15','BR-CO-16':'BR-FXEXT-CO-16','BR-S-09':'BR-FXEXT-S-09b'}.get(rid,rid) if profile=='zugferd-extended' else rid)
  r=by_id.get(target_id)
  if not r or not r.get('runtime'):gaps.append({'id':rid,'status':'not_materialized','reason':'target ID not emitted by this profile runtime'});continue
  if profile=='zugferd-basic-wl' and rid in ('BR-CO-10','BR-S-08'):
   gaps.append({'id':rid,'status':'not_materialized','reason':'BASIC WL synthetic seed has no invoice-line group; confirm profile reachability before designing a case'});continue
  severity=overrides.get(target_id,('warning' if r['runtime'][0].get('severity')=='warning' else 'error')).replace('fatal','error')
  try:
   if syntax=='ubl':
    legal=base.find(CAC+'LegalMonetaryTotal');subtotal=base.find(CAC+'TaxTotal/'+CAC+'TaxSubtotal');targets={'BR-CO-10':legal.find(CBC+'LineExtensionAmount'),'BR-CO-15':legal.find(CBC+'TaxInclusiveAmount'),'BR-CO-16':legal.find(CBC+'PayableAmount'),'BR-CO-17':subtotal.find(CBC+'TaxAmount'),'BR-S-08':subtotal.find(CBC+'TaxableAmount'),'BR-S-09':subtotal.find(CBC+'TaxAmount')}
   else:
    settlement=base.find('./'+RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeSettlement');legal=settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation');tax=settlement.find(RAM+'ApplicableTradeTax');targets={'BR-CO-10':legal.find(RAM+'LineTotalAmount'),'BR-CO-15':legal.find(RAM+'GrandTotalAmount'),'BR-CO-16':legal.find(RAM+'DuePayableAmount'),'BR-CO-17':tax.find(RAM+'CalculatedAmount') if tax is not None else None,'BR-S-08':tax.find(RAM+'BasisAmount') if tax is not None else None,'BR-S-09':tax.find(RAM+'CalculatedAmount') if tax is not None else None}
   node=targets[rid]
   if node is None:raise ValueError('seed lacks required amount or VAT context')
   relative=next(i for i,n in enumerate(base.iter()) if n is node)
  except (AttributeError,ValueError,StopIteration) as e:gaps.append({'id':rid,'status':'not_materialized','reason':str(e)});continue
  for outcome in ('success','error'):
   doc=copy.deepcopy(base)
   if outcome=='error':list(doc.iter())[relative].text={'BR-CO-10':'101.00','BR-CO-15':'120.00','BR-CO-16':'120.00','BR-CO-17':'21.00','BR-S-08':'110.00','BR-S-09':'21.00'}[rid]
   data=ET.tostring(doc,encoding='utf-8',xml_declaration=True);name=target_id+'-'+outcome+'.xml';(root/name).write_bytes(data)
   cases.append({'path':name,'sha256':sha(data),'expectedRule':target_id,'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome=='error' else None,'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),'seed':seed_desc,'verified':False,'qualification':'Independently constructed arithmetic scenario; XSD, other rules, target outcome and positive context firing are unverified. Negative changes one amount and may overlap additional diagnostics.'})
  gaps.append({'id':target_id,'status':'pair_materialized_unverified','source_semantic_case':rid})
 (root/'manifest.json').write_text(json.dumps({'profile':profile,'cases':cases},indent=2)+'\n')
 (inv/(profile+'-complex-tax-candidates.json')).write_text(json.dumps({'profile':profile,'rules':gaps},indent=2)+'\n')
