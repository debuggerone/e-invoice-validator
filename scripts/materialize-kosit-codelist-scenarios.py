#!/usr/bin/env python3
"""Adapt existing project-authored code-list witnesses to exact KoSIT scenarios."""
import json,hashlib,xml.etree.ElementTree as ET
from pathlib import Path
base=Path('tests/Conformance/generated');basic='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0';variants={'cius':'','extension':'#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0','cvd':'#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9'};scenarios=json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios'];b='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';a='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
for folder in ('xrechnung-ubl-invoice','xrechnung-ubl-creditnote','xrechnung-cii'):
 iscii=folder.endswith('cii');credit=folder.endswith('creditnote');dest=base/folder/'rule-kosit';p=dest/'manifest.json';manifest=json.loads(p.read_text());src=base/('xrechnung-cii' if iscii else 'peppol-bis-billing')/'codelist-static';cases=json.loads((src/'manifest.json').read_text())['cases']
 for mode,suffix in variants.items():
  if mode=='extension' and credit:continue
  identity=basic+suffix;scenario=next(s for s in scenarios if identity in s['document_identifiers'] and s['syntax']==('cii' if iscii else 'ubl-creditnote' if credit else 'ubl-invoice'));overrides={x['rule_id']:x['level'] for x in scenario['severity_overrides']}
  for case in cases:
   rule=case['expectedRule']
   if not rule.startswith('BR-CL-'):continue
   source=src/case['path'];data=source.read_bytes();tree=ET.fromstring(data)
   if iscii:
    ns={'r':'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100','a':'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'};tree.find('./r:ExchangedDocumentContext/a:GuidelineSpecifiedDocumentContextParameter/a:ID',ns).text=identity
   else:
    tree.find('./'+b+'CustomizationID').text=identity
    if not credit and tree.tag.endswith('}CreditNote'):
     tree.tag='{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice'
     for e in tree.iter():
      if e.tag==a+'CreditNoteLine':e.tag=a+'InvoiceLine'
      elif e.tag==b+'CreditedQuantity':e.tag=b+'InvoicedQuantity'
      elif e.tag==b+'CreditNoteTypeCode':e.tag=b+'InvoiceTypeCode';e.text='380' if e.text in ('381','384') else e.text
    if credit:
     tree.tag='{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote'
     for e in tree.iter():
      if e.tag==a+'InvoiceLine':e.tag=a+'CreditNoteLine'
      elif e.tag==b+'InvoicedQuantity':e.tag=b+'CreditedQuantity'
      elif e.tag==b+'InvoiceTypeCode':e.tag=b+'CreditNoteTypeCode';e.text='381' if e.text in ('380','384') else e.text
   content=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';name=mode+'-codes-'+case['path'];(dest/name).write_bytes(content);bad=case['expectedRuleOutcome']=='error';sev=overrides.get(rule,case.get('expectedSeverity') or 'error');sev='error' if sev=='fatal' else sev
   entry={'path':name,'sha256':hashlib.sha256(content).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':case['expectedRuleOutcome'],'expectedSeverity':sev if bad else None,'expectedSpecificationId':identity,'scenario':mode,'sourceSha256':case.get('sourceRuleSha256'),'seed':str(source),'seedSha256':hashlib.sha256(data).hexdigest(),'verified':False,'qualification':'Code-list candidate adapted from project-authored syntax seed; source version, schema handling and scenario outcome require #81 replay.'}
   if bad:entry['expectedStage']=case.get('expectedStage','rule-or-schema')
   manifest['cases']=[c for c in manifest['cases'] if c['path']!=name];manifest['cases'].append(entry)
 p.write_text(json.dumps(manifest,indent=2)+'\n')
