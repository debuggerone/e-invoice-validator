#!/usr/bin/env python3
"""Create unverified KoSIT UBL temporary-rule witness pairs."""
import json,hashlib,xml.etree.ElementTree as ET
from pathlib import Path
base=Path('tests/Conformance/generated');basic='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0';variants={'cius':'','extension':'#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0','cvd':'#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9'};asset='resources/xrechnung/3.0.2/xsl/XRechnung-UBL-validation.xsl';sourcehash=hashlib.sha256((Path('var/kosit-witness-source/config')/asset).read_bytes()).hexdigest();ns={'a':'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2','b':'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'};a='{'+ns['a']+'}';b='{'+ns['b']+'}'
for folder in ('xrechnung-ubl-invoice','xrechnung-ubl-creditnote'):
 root=base/folder;dest=root/'rule-kosit';seed=root/'baseline.xml';data=seed.read_bytes();p=dest/'manifest.json';manifest=json.loads(p.read_text());credit=folder.endswith('creditnote')
 for mode,suffix in variants.items():
  if mode=='extension' and credit:continue
  for rid in ('2','6','CVD-01'):
   if rid=='CVD-01' and mode!='cvd':continue
   rule='BR-TMP-'+rid
   for outcome in ('success','error'):
    tree=ET.fromstring(data);identity=basic+suffix;tree.find('./b:CustomizationID',ns).text=identity;bad=outcome=='error'
    if rid=='2':
     doc=ET.Element(a+'AdditionalDocumentReference');ET.SubElement(doc,b+'ID').text='DOC';ref=ET.SubElement(ET.SubElement(doc,a+'Attachment'),a+'ExternalReference');ET.SubElement(ref,b+'URI').text='relative' if bad else 'https://example.org/doc';anchor=tree.find('./a:AccountingSupplierParty',ns);tree.insert(list(tree).index(anchor),doc)
    elif rid=='6':
     if bad:tree.find('./b:IssueDate',ns).text='20261209'
    else:
     item=tree.find('./a:'+('CreditNoteLine' if credit else 'InvoiceLine')+'/a:Item',ns);classification=ET.Element(a+'CommodityClassification');ET.SubElement(classification,b+'ItemClassificationCode',{'listID':'INVALID' if bad else 'CVD'}).text='M1';anchor=item.find('./a:ClassifiedTaxCategory',ns);item.insert(list(item).index(anchor),classification)
    content=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';name=mode+'-'+rule+'-'+outcome+'.xml';(dest/name).write_bytes(content);entry={'path':name,'sha256':hashlib.sha256(content).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':('warning' if rid=='6' else 'error') if bad else None,'expectedSpecificationId':identity,'scenario':mode,'sourcePath':asset,'sourceSha256':sourcehash,'seed':str(seed),'seedSha256':hashlib.sha256(data).hexdigest(),'verified':False,'qualification':'Rule-targeted temporary-rule candidate; schema validity, selector, rule context and actual outcome await CI (#81). Other rule failures may coexist.'}
    if bad and rid=='6':entry['expectedStage']='xsd'
    manifest['cases']=[c for c in manifest['cases'] if c['path']!=name];manifest['cases'].append(entry)
 p.write_text(json.dumps(manifest,indent=2)+'\n')
