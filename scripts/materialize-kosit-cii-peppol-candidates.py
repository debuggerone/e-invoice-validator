#!/usr/bin/env python3
"""Materialize unverified CII Peppol rule pairs for the three pinned KoSIT scenarios.

The private KoSIT release must be extracted to var/kosit-witness-source/config.
The paired XML and manifests are project fixtures; CI supplies rule evidence.
"""
import json,hashlib,copy,xml.etree.ElementTree as ET
from pathlib import Path
root=Path('tests/Conformance/generated/xrechnung-cii');dest=root/'rule-kosit';seed=root/'baseline.xml';data=seed.read_bytes();p=dest/'manifest.json';manifest=json.loads(p.read_text());asset='resources/xrechnung/3.0.2/xsl/XRechnung-CII-validation.xsl';sourcehash=hashlib.sha256((Path('var/kosit-witness-source/config')/asset).read_bytes()).hexdigest()
ns={'r':'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100','a':'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100','u':'urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100'};a='{'+ns['a']+'}';u='{'+ns['u']+'}';basic='urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0';variants={'cius':'','extension':'#conformant#urn:xeinkauf.de:kosit:extension:xrechnung_3.0','cvd':'#compliant#urn:xeinkauf.de:kosit:xrechnung:cvd_0.9'}
rules=('001','005','008','010','020','040','041','042','043-1','043-2','044','046','053','054','055','061','101','110','111','120','121','130')
def add(parent,tag,text=None,attrs=None):
 node=ET.SubElement(parent,a+tag,attrs or {});node.text=text;return node
def indicator(parent,value):
 node=add(parent,'ChargeIndicator');ET.SubElement(node,u+'Indicator').text=value
for mode,suffix in variants.items():
 for rid in rules:
  rule='PEPPOL-EN16931-R'+rid
  for outcome in ('success','error'):
   tree=ET.fromstring(data);identity=basic+suffix;tree.find('./r:ExchangedDocumentContext/a:GuidelineSpecifiedDocumentContextParameter/a:ID',ns).text=identity;bad=outcome=='error';ctx=tree.find('./r:ExchangedDocumentContext',ns);tx=tree.find('./r:SupplyChainTradeTransaction',ns);agreement=tx.find('./a:ApplicableHeaderTradeAgreement',ns);settle=tx.find('./a:ApplicableHeaderTradeSettlement',ns);line=tx.find('./a:IncludedSupplyChainTradeLineItem',ns);lineagree=line.find('./a:SpecifiedLineTradeAgreement',ns);linesettle=line.find('./a:SpecifiedLineTradeSettlement',ns);price=lineagree.find('./a:NetPriceProductTradePrice',ns);total=settle.find('./a:SpecifiedTradeSettlementHeaderMonetarySummation',ns)
   if rid=='001' and bad:ctx.remove(ctx.find('./a:BusinessProcessSpecifiedDocumentContextParameter',ns))
   elif rid=='005':
    n=ET.Element(a+'TaxCurrencyCode');n.text='EUR' if bad else 'USD';settle.insert(1,n)
   elif rid=='008' and bad:add(agreement,'BuyerReference','')
   elif rid in ('010','020'):
    party=agreement.find('./a:'+('BuyerTradeParty' if rid=='010' else 'SellerTradeParty'),ns)
    if not bad:add(add(party,'URIUniversalCommunication'),'URIID','5790000435968',{'schemeID':'0088'})
   elif rid in ('040','041','042','043-1','043-2'):
    parent=price if rid=='043-2' else settle;tag='AppliedTradeAllowanceCharge' if rid=='043-2' else 'SpecifiedTradeAllowanceCharge';n=add(parent,tag);indicator(n,'1' if bad and rid.startswith('043') else 'false')
    if not (bad and rid=='042'):add(n,'CalculationPercent','10')
    if not (bad and rid=='041'):add(n,'BasisAmount','100.00')
    add(n,'ActualAmount','20.00' if bad and rid=='040' else '10.00')
   elif rid in ('044','046'):
    gross=ET.Element(a+'GrossPriceProductTradePrice');add(gross,'ChargeAmount','100.00');ch=add(gross,'AppliedTradeAllowanceCharge');indicator(ch,'true' if bad and rid=='044' else 'false');add(ch,'ActualAmount','10.00' if not(bad and rid=='046') else '40.00');lineagree.insert(0,gross);price.find('./a:ChargeAmount',ns).text='90.00'
   elif rid in ('053','054','055'):
    if rid in ('054','055'):
     n=ET.Element(a+'TaxCurrencyCode');n.text='USD';settle.insert(1,n)
    tax=total.find('./a:TaxTotalAmount',ns)
    if rid=='053' and bad:total.insert(list(total).index(tax)+1,copy.deepcopy(tax))
    elif rid=='054' and not bad:
     extra=copy.deepcopy(tax);extra.set('currencyID','USD');total.insert(list(total).index(tax)+1,extra)
    elif rid=='055':
     extra=copy.deepcopy(tax);extra.set('currencyID','USD');extra.text='-19.00' if bad else '19.00';total.insert(list(total).index(tax)+1,extra)
   elif rid=='061':
    means=ET.Element(a+'SpecifiedTradeSettlementPaymentMeans');add(means,'TypeCode','59');settle.insert(1,means);terms=settle.find('./a:SpecifiedTradePaymentTerms',ns)
    if not bad:add(terms,'DirectDebitMandateID','MANDATE-1')
   elif rid=='101':
    n=add(linesettle,'AdditionalReferencedDocument');add(n,'IssuerAssignedID','REF');add(n,'TypeCode','916' if bad else '130')
   elif rid in ('110','111'):
    header=ET.Element(a+'BillingSpecifiedPeriod');lineperiod=ET.Element(a+'BillingSpecifiedPeriod');name='StartDateTime' if rid=='110' else 'EndDateTime'
    for par,val in ((header,'20261210'),(lineperiod,('20261209' if rid=='110' else '20261211') if bad else '20261210')):
     n=add(par,name);ET.SubElement(n,u+'DateTimeString',{'format':'102'}).text=val
    settle.insert(list(settle).index(total),header);linesettle.insert(list(linesettle).index(linesettle.find('./a:SpecifiedTradeSettlementLineMonetarySummation',ns)),lineperiod)
   elif rid=='120' and bad:linesettle.find('./a:SpecifiedTradeSettlementLineMonetarySummation/a:LineTotalAmount',ns).text='5.00'
   elif rid in ('121','130'):
    n=add(price,'BasisQuantity','0' if bad and rid=='121' else '1',{'unitCode':'HUR' if bad and rid=='130' else 'C62'})
   content=ET.tostring(tree,encoding='utf-8',xml_declaration=True)+b'\n';name=mode+'-'+rule+'-'+outcome+'.xml';(dest/name).write_bytes(content);entry={'path':name,'sha256':hashlib.sha256(content).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':('warning' if rid=='120' else 'error') if bad else None,'expectedSpecificationId':identity,'scenario':mode,'sourcePath':asset,'sourceSha256':sourcehash,'seed':str(seed),'seedSha256':hashlib.sha256(data).hexdigest(),'verified':False,'qualification':'Rule-targeted KoSIT CII candidate; schema validity, selector, rule context and actual outcome await CI (#81). Other rule failures may coexist.'}
   manifest['cases']=[c for c in manifest['cases'] if c['path']!=name];manifest['cases'].append(entry)
p.write_text(json.dumps(manifest,indent=2)+'\n')
