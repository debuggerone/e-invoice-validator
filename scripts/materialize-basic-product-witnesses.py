#!/usr/bin/env python3
"""Generate synthetic BASIC product-classification assertion candidates."""
import copy,hashlib,importlib.util,json
from xml.etree import ElementTree as ET
s=importlib.util.spec_from_file_location('b','scripts/materialize-business-tax-witnesses.py'); b=importlib.util.module_from_spec(s);s.loader.exec_module(b)
RAM,RSM=b.RAM,b.RSM
profile='zugferd-basic'; folder=b.ROOT/profile/'rule-complex'; seed_file=folder/'BR-S-09-success.xml'; seed=ET.parse(seed_file).getroot(); source_file=next(b.INV.glob(profile+'-source-runtime-*.json')); source=json.loads(source_file.read_text()); rows=source.get('rule_ids',source.get('cen_rule_ids',[])); by_id={x['id']:x for x in rows}; manifest_path=folder/'manifest.json'; manifest=json.loads(manifest_path.read_text()); cases=[]
for rule in ('BR-54','BR-65'):
 info=by_id.get(rule)
 if not info or not info.get('runtime'):continue
 for outcome in ('success','error'):
  doc=copy.deepcopy(seed); product=doc.find(RSM+'SupplyChainTradeTransaction/'+RAM+'IncludedSupplyChainTradeLineItem/'+RAM+'SpecifiedTradeProduct')
  if rule=='BR-54':
   characteristic=ET.SubElement(product,RAM+'ApplicableProductCharacteristic'); ET.SubElement(characteristic,RAM+'Description').text='Colour'
   if outcome=='success': ET.SubElement(characteristic,RAM+'Value').text='Blue'
  else:
   classification=ET.SubElement(product,RAM+'DesignatedProductClassification'); code=ET.SubElement(classification,RAM+'ClassCode');code.text='1234'
   if outcome=='success':code.set('listID','STI')
  xml=ET.tostring(doc,encoding='utf-8',xml_declaration=True);name=rule+'-active-product-'+outcome+'.xml';(folder/name).write_bytes(xml)
  cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':(info['runtime'][0].get('severity') or 'fatal').replace('fatal','error') if outcome=='error' else None,'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',{}).get('sha256'),'seed':str(seed_file),'verified':False,'qualification':'The item characteristic or classification exists in both cases; XSD, rule outcome and unrelated diagnostics remain unverified.'})
paths={x['path'] for x in cases};manifest['cases']=[x for x in manifest['cases'] if x['path'] not in paths]+cases;manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
