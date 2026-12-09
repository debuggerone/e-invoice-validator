#!/usr/bin/env python3
"""Create unverified KoSIT CII temporary-rule witness pairs."""
import json,hashlib,copy,xml.etree.ElementTree as ET
from pathlib import Path
root=Path('tests/Conformance/generated/xrechnung-cii');dest=root/'rule-kosit';seed=root/'baseline.xml';data=seed.read_bytes();p=dest/'manifest.json';manifest=json.loads(p.read_text());asset='resources/xrechnung/3.0.2/xsl/XRechnung-CII-validation.xsl';sourcehash=hashlib.sha256((Path('var/kosit-witness-source/config')/asset).read_bytes()).hexdigest();ns={'r':'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100','a':'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100','u':'urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100'};a='{'+ns['a']+'}';basic='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0';variants={'cius':'','extension':'#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0','cvd':'#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9'}
for mode,suffix in variants.items():
 for rid in ('2','3','4','5','7','CVD-01'):
  if rid=='CVD-01' and mode!='cvd':continue
  rule='BR-TMP-'+rid
  for outcome in ('success','error'):
   tree=ET.fromstring(data);identity=basic+suffix;tree.find('./r:ExchangedDocumentContext/a:GuidelineSpecifiedDocumentContextParameter/a:ID',ns).text=identity;bad=outcome=='error';tx=tree.find('./r:SupplyChainTradeTransaction',ns);agreement=tx.find('./a:ApplicableHeaderTradeAgreement',ns);line=tx.find('./a:IncludedSupplyChainTradeLineItem',ns)
   if rid in ('2','4','5'):
    doc=ET.SubElement(agreement,a+'AdditionalReferencedDocument');ET.SubElement(doc,a+'IssuerAssignedID').text='DOC';ET.SubElement(doc,a+'TypeCode').text='916'
    if rid=='2':ET.SubElement(doc,a+'URIID').text='relative' if bad else 'https://example.org/document'
    elif rid=='4':
     n=ET.SubElement(doc,a+'Name');n.text='Description'
     if bad:doc.append(copy.deepcopy(n))
    else:
     n=ET.SubElement(doc,a+'AttachmentBinaryObject',{'mimeCode':'application/pdf','filename':'one.pdf'});n.text='cGRm'
     if bad:doc.append(copy.deepcopy(n))
   elif rid=='7':
    date=tree.find('./r:ExchangedDocument/a:IssueDateTime/u:DateTimeString',ns)
    if bad:date.set('format','203')
   elif rid=='3':
    la=line.find('./a:SpecifiedLineTradeAgreement',ns);net=la.find('./a:NetPriceProductTradePrice',ns);gross=ET.Element(a+'GrossPriceProductTradePrice');ET.SubElement(gross,a+'ChargeAmount').text='100.00';ET.SubElement(gross,a+'BasisQuantity',{'unitCode':'C62'}).text='2' if bad else '1';la.insert(0,gross);ET.SubElement(net,a+'BasisQuantity',{'unitCode':'C62'}).text='1'
   else:
    prod=line.find('./a:SpecifiedTradeProduct',ns);classif=ET.SubElement(prod,a+'DesignatedProductClassification');ET.SubElement(classif,a+'ClassCode',{'listID':'INVALID' if bad else 'CVD'}).text='M1'
   content=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';name=mode+'-'+rule+'-'+outcome+'.xml';(dest/name).write_bytes(content);entry={'path':name,'sha256':hashlib.sha256(content).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':('warning' if rid in ('4','5','7') else 'error') if bad else None,'expectedSpecificationId':identity,'scenario':mode,'sourcePath':asset,'sourceSha256':sourcehash,'seed':str(seed),'seedSha256':hashlib.sha256(data).hexdigest(),'verified':False,'qualification':'Rule-targeted temporary-rule candidate; schema validity, selector, rule context and actual outcome await CI (#81). Other rule failures may coexist.'};manifest['cases']=[c for c in manifest['cases'] if c['path']!=name];manifest['cases'].append(entry)
p.write_text(json.dumps(manifest,indent=2)+'\n')
