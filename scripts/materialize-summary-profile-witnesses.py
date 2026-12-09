#!/usr/bin/env python3
"""Generate bounded arithmetic witnesses for line-free FeRD profiles."""
import copy,hashlib,importlib.util,json
from xml.etree import ElementTree as ET

def load(name,path):
 s=importlib.util.spec_from_file_location(name,path); m=importlib.util.module_from_spec(s); s.loader.exec_module(m); return m
b=load('b','scripts/materialize-business-tax-witnesses.py'); d=load('d','scripts/materialize-remaining-decimal-witnesses.py'); co=load('co','scripts/materialize-remaining-business-rules.py')
RAM,RSM=b.RAM,b.RSM
for profile in ('zugferd-minimum','zugferd-basic-wl'):
 folder=b.ROOT/profile/'rule-complex'; folder.mkdir(parents=True,exist_ok=True); source_file=next(b.INV.glob(profile+'-source-runtime-*.json')); source=json.loads(source_file.read_text()); rows=source.get('rule_ids',source.get('cen_rule_ids',[])); by_id={x['id']:x for x in rows}; seed_file=b.ROOT/profile/('positive.xml' if profile.endswith('minimum') else 'rule-complex/BR-S-09-success.xml'); seed=ET.parse(seed_file).getroot()
 sums=seed.find(RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeSettlement/'+RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
 if sums.find(RAM+'LineTotalAmount') is None:
  line_total=ET.Element(RAM+'LineTotalAmount'); line_total.text='100.00'; sums.insert(0,line_total)
 manifest_path=folder/'manifest.json'; manifest=json.loads(manifest_path.read_text()) if manifest_path.exists() else {'profile':profile,'cases':[]}; cases=[]
 for rule in ('BR-CO-03','BR-CO-09','BR-CO-11','BR-CO-12','BR-CO-13','BR-CO-18','BR-CO-19','BR-CO-21','BR-CO-22','BR-CO-26','BR-DEC-01','BR-DEC-02','BR-DEC-05','BR-DEC-06','BR-DEC-09','BR-DEC-10','BR-DEC-11','BR-DEC-12','BR-DEC-13','BR-DEC-14','BR-DEC-15','BR-DEC-16','BR-DEC-17','BR-DEC-18'):
  info=by_id.get(rule)
  if not info or not info.get('runtime'): continue
  n=rule[-2:]; severity=(info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
  for outcome in ('success','error'):
   if rule.startswith('BR-CO-'):
    if n in ('11','12'): doc=b.adjustment_case(seed,'cii',n=='12',outcome)
    elif n=='13': doc=b.arithmetic_case(seed,'cii','13',outcome)
    else: doc=co.construct(seed,'cii',n,outcome)
   elif n in ('09','12','13','14','18'):
    doc=copy.deepcopy(seed); s=doc.find(RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeSettlement/'+RAM+'SpecifiedTradeSettlementHeaderMonetarySummation'); name={'09':'LineTotalAmount','12':'TaxBasisTotalAmount','13':'TaxTotalAmount','14':'GrandTotalAmount','18':'DuePayableAmount'}[n]; node=s.find(RAM+name)
    if outcome=='error': node.text += '1'
   else: doc=d.construct(seed,'cii',n,outcome)
   if profile=='zugferd-minimum' and rule in ('BR-CO-09','BR-CO-26','BR-DEC-12','BR-DEC-13','BR-DEC-14','BR-DEC-18'):
    # MINIMUM does not allow LineTotalAmount; it was only used as a temporary
    # shared construction aid and must not mask these independent predicates.
    summary=doc.find(RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeSettlement/'+RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
    line=summary.find(RAM+'LineTotalAmount')
    if line is not None:summary.remove(line)
    if rule=='BR-DEC-13' and outcome=='error':
     amount=summary.find(RAM+'TaxTotalAmount');amount.text=amount.text[:-1]+'1'
   xml=ET.tostring(doc,encoding='utf-8',xml_declaration=True); name=rule+'-summary-'+outcome+'.xml'; (folder/name).write_bytes(xml)
   cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome=='error' else None,'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',{}).get('sha256'),'seed':str(seed_file),'verified':False,'qualification':'Line-free profile candidate; inserted modeled total or active summary context. Schema, applicability and rule outcome are unverified.'})
   if profile=='zugferd-basic-wl' and rule=='BR-CO-18' and outcome=='error':cases[-1]['expectedStage']='xsd'
 paths={x['path'] for x in cases}; manifest['cases']=[x for x in manifest['cases'] if x['path'] not in paths]+cases; manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
