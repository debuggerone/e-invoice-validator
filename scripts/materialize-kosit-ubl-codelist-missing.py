#!/usr/bin/env python3
"""Populate UBL code-list contexts missing from existing shared candidates."""
import json,hashlib,xml.etree.ElementTree as ET
from pathlib import Path
base=Path('tests/Conformance/generated');basic='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0';variants={'cius':'','extension':'#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0','cvd':'#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9'};asset='resources/ubl/2.1/xsl/EN16931-UBL-validation.xsl';sourcehash=hashlib.sha256((Path('var/kosit-witness-source/config')/asset).read_bytes()).hexdigest();ns={'a':'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2','b':'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'};a='{'+ns['a']+'}';b='{'+ns['b']+'}'
for folder in ('xrechnung-ubl-invoice','xrechnung-ubl-creditnote'):
 root=base/folder;dest=root/'rule-kosit';seed=root/'baseline.xml';data=seed.read_bytes();p=dest/'manifest.json';manifest=json.loads(p.read_text());credit=folder.endswith('creditnote')
 for mode,suffix in variants.items():
  if mode=='extension' and credit:continue
  for rid in ('03','05','08','11','15','18','21','26'):
   rule='BR-CL-'+rid
   for outcome in ('success','error'):
    tree=ET.fromstring(data);identity=basic+suffix;tree.find('./b:CustomizationID',ns).text=identity;bad=outcome=='error';line=tree.find('./a:'+('CreditNoteLine' if credit else 'InvoiceLine'),ns);item=line.find('./a:Item',ns)
    if rid=='03':
     if bad:line.find('./b:LineExtensionAmount',ns).set('currencyID','INVALID')
    elif rid=='05':
     node=ET.Element(b+'TaxCurrencyCode');node.text='INVALID' if bad else 'EUR';anchor=tree.find('./b:DocumentCurrencyCode',ns);tree.insert(list(tree).index(anchor)+1,node)
    elif rid=='08':tree.find('./b:Note',ns).text='#BAD# text' if bad else '#AAA# text'
    elif rid=='11':tree.find('./a:AccountingSupplierParty/a:Party/a:PartyLegalEntity/b:CompanyID',ns).set('schemeID','INVALID' if bad else '0088')
    elif rid=='15':
     country=ET.Element(a+'OriginCountry');ET.SubElement(country,b+'IdentificationCode').text='INVALID' if bad else 'DE';anchor=item.find('./a:ClassifiedTaxCategory',ns);item.insert(list(item).index(anchor),country)
    elif rid=='18':
     if bad:item.find('./a:ClassifiedTaxCategory/b:ID',ns).text='INVALID'
    elif rid=='21':
     node=ET.Element(a+'StandardItemIdentification');ET.SubElement(node,b+'ID',{'schemeID':'INVALID' if bad else '0088'}).text='5790000435968';anchor=item.find('./a:ClassifiedTaxCategory',ns);item.insert(list(item).index(anchor),node)
    else:
     location=tree.find('./a:Delivery/a:DeliveryLocation',ns);node=ET.Element(b+'ID',{'schemeID':'INVALID' if bad else '0088'});node.text='5790000435968';location.insert(0,node)
    content=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';name=mode+'-'+rule+'-'+outcome+'.xml';(dest/name).write_bytes(content);entry={'path':name,'sha256':hashlib.sha256(content).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':('warning' if rid=='21' else 'error') if bad else None,'expectedSpecificationId':identity,'scenario':mode,'sourcePath':asset,'sourceSha256':sourcehash,'seed':str(seed),'seedSha256':hashlib.sha256(data).hexdigest(),'verified':False,'qualification':'Rule-targeted code-list candidate; schema validity, selector, rule context and actual outcome await CI (#81). Other rule failures may coexist.'}
    if bad:entry['expectedStage']='rule-or-schema'
    manifest['cases']=[c for c in manifest['cases'] if c['path']!=name];manifest['cases'].append(entry)
 p.write_text(json.dumps(manifest,indent=2)+'\n')
