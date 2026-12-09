#!/usr/bin/env python3
"""Materialize unverified UBL Peppol pairs for pinned KoSIT scenarios."""
import json,hashlib,copy,xml.etree.ElementTree as ET
from pathlib import Path
ns={'a':'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2','b':'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'};a='{'+ns['a']+'}';b='{'+ns['b']+'}';basic='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0';variants={'cius':'','extension':'#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0','cvd':'#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9'};rules=('001','005','008','010','020','040','041','042','043','044','046','053','054','055','061','101','110','111','120','121','130');asset='resources/xrechnung/3.0.2/xsl/XRechnung-UBL-validation.xsl';sourcehash=hashlib.sha256((Path('var/kosit-witness-source/config')/asset).read_bytes()).hexdigest()
def add(parent,tag,text=None,attrs=None):
 node=ET.SubElement(parent,b+tag,attrs or {});node.text=text;return node
for folder in ('xrechnung-ubl-invoice','xrechnung-ubl-creditnote'):
 root=Path('tests/Conformance/generated')/folder;dest=root/'rule-kosit';seed=root/'baseline.xml';data=seed.read_bytes();p=dest/'manifest.json';manifest=json.loads(p.read_text());credit=folder.endswith('creditnote')
 for mode,suffix in variants.items():
  if mode=='extension' and credit:continue
  for rid in rules:
   rule='PEPPOL-EN16931-R'+rid
   for outcome in ('success','error'):
    tree=ET.fromstring(data);identity=basic+suffix;tree.find('./b:CustomizationID',ns).text=identity;bad=outcome=='error';line=tree.find('./a:'+('CreditNoteLine' if credit else 'InvoiceLine'),ns);price=line.find('./a:Price',ns);tax=tree.find('./a:TaxTotal',ns);currency=tree.find('./b:DocumentCurrencyCode',ns).text
    if rid=='001' and bad:tree.remove(tree.find('./b:ProfileID',ns))
    elif rid=='005':
     n=ET.Element(b+'TaxCurrencyCode');n.text=currency if bad else 'EUR' if currency!='EUR' else 'USD';anchor=tree.find('./b:DocumentCurrencyCode',ns);tree.insert(list(tree).index(anchor)+1,n)
    elif rid=='008' and bad:add(tree,'Note','')
    elif rid in ('010','020') and bad:
     party=tree.find('./a:'+('AccountingCustomerParty' if rid=='010' else 'AccountingSupplierParty')+'/a:Party',ns);party.remove(party.find('./b:EndpointID',ns))
    elif rid in ('040','041','042','043','044','046'):
     parent=price if rid in ('044','046') else line;node=ET.Element(a+'AllowanceCharge');add(node,'ChargeIndicator','1' if bad and rid=='043' else 'true' if bad and rid=='044' else 'false')
     if rid not in ('044','046'):
      if not(bad and rid=='042'):add(node,'MultiplierFactorNumeric','10')
     add(node,'Amount','20.00' if bad and rid=='040' else '10.00',{'currencyID':currency})
     if not(bad and rid=='041'):add(node,'BaseAmount','100.00',{'currencyID':currency})
     if rid=='046':price.find('./b:PriceAmount',ns).text='90.00' if not bad else '60.00'
     if parent is line:
      anchor=line.find('./a:Item',ns);line.insert(list(line).index(anchor),node)
     else:parent.append(node)
    elif rid in ('053','054','055'):
     if rid in ('054','055'):
      n=ET.Element(b+'TaxCurrencyCode');n.text='EUR' if currency!='EUR' else 'USD';anchor=tree.find('./b:DocumentCurrencyCode',ns);tree.insert(list(tree).index(anchor)+1,n)
     if rid=='053' and bad:tree.insert(list(tree).index(tax)+1,copy.deepcopy(tax))
     elif rid in ('054','055') and (not bad or rid=='055'):
      extra=ET.Element(a+'TaxTotal');add(extra,'TaxAmount','-19.00' if bad and rid=='055' else '19.00',{'currencyID':'EUR' if currency!='EUR' else 'USD'});tree.insert(list(tree).index(tax)+1,extra)
    elif rid=='061':
     means=tree.find('./a:PaymentMeans',ns);means.find('./b:PaymentMeansCode',ns).text='59';mandate=ET.SubElement(means,a+'PaymentMandate')
     if not bad:add(mandate,'ID','MANDATE-1')
    elif rid=='101':
     n=ET.Element(a+'DocumentReference');add(n,'ID','REF');add(n,'DocumentTypeCode','916' if bad else '130');anchor=line.find('./a:Item',ns);line.insert(list(line).index(anchor),n)
    elif rid in ('110','111'):
     header=tree.find('./a:InvoicePeriod',ns);name='StartDate' if rid=='110' else 'EndDate';hv=header.find('./b:'+name,ns).text;period=ET.Element(a+'InvoicePeriod');add(period,name,('2018-08-31' if rid=='110' else '2018-10-01') if bad else hv);anchor=line.find('./a:Item',ns);line.insert(list(line).index(anchor),period)
    elif rid=='120' and bad:line.find('./b:LineExtensionAmount',ns).text='0.01'
    elif rid in ('121','130'):
     add(price,'BaseQuantity','0' if bad and rid=='121' else '1',{'unitCode':'HUR' if bad and rid=='130' else line.find('./b:'+('CreditedQuantity' if credit else 'InvoicedQuantity'),ns).get('unitCode')})
    content=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';name=mode+'-'+rule+'-'+outcome+'.xml';(dest/name).write_bytes(content);entry={'path':name,'sha256':hashlib.sha256(content).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':('warning' if rid=='120' else 'error') if bad else None,'expectedSpecificationId':identity,'scenario':mode,'sourcePath':asset,'sourceSha256':sourcehash,'seed':str(seed),'seedSha256':hashlib.sha256(data).hexdigest(),'verified':False,'qualification':'Rule-targeted KoSIT UBL candidate; schema validity, selector, rule context and actual outcome await CI (#81). Other rule failures may coexist.'};manifest['cases']=[c for c in manifest['cases'] if c['path']!=name];manifest['cases'].append(entry)
 p.write_text(json.dumps(manifest,indent=2)+'\n')
