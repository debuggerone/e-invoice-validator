#!/usr/bin/env python3
"""Complete project-owned BASIC WL seed contexts without undoing negative mutations."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
root=Path('tests/Conformance/generated/zugferd-basic-wl')
rsm='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
udt='{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}'
paths={
 'line':rsm+'SupplyChainTradeTransaction/'+ram+'ApplicableHeaderTradeSettlement/'+ram+'SpecifiedTradeSettlementHeaderMonetarySummation/'+ram+'LineTotalAmount',
 'buyer':rsm+'SupplyChainTradeTransaction/'+ram+'ApplicableHeaderTradeAgreement/'+ram+'BuyerTradeParty/'+ram+'PostalTradeAddress/'+ram+'CountryID',
 'delivery':rsm+'SupplyChainTradeTransaction/'+ram+'ApplicableHeaderTradeDelivery/'+ram+'ActualDeliverySupplyChainEvent',
 'terms':rsm+'SupplyChainTradeTransaction/'+ram+'ApplicableHeaderTradeSettlement/'+ram+'SpecifiedTradePaymentTerms'}
def presence(path):
 d=ET.parse(path).getroot();return {k:d.find(v) is not None for k,v in paths.items()}
def repair(path,skip=frozenset()):
 doc=ET.parse(path).getroot();tx=doc.find(rsm+'SupplyChainTradeTransaction')
 if tx is None:return
 changed=False
 settlement=tx.find(ram+'ApplicableHeaderTradeSettlement');summation=settlement.find(ram+'SpecifiedTradeSettlementHeaderMonetarySummation') if settlement is not None else None
 if 'line' not in skip and summation is not None and summation.find(ram+'LineTotalAmount') is None:
  node=ET.Element(ram+'LineTotalAmount');node.text='100.00';summation.insert(0,node);changed=True
 agreement=tx.find(ram+'ApplicableHeaderTradeAgreement');buyer=agreement.find(ram+'BuyerTradeParty') if agreement is not None else None
 if 'buyer' not in skip and buyer is not None:
  address=buyer.find(ram+'PostalTradeAddress')
  if address is None:
   address=ET.Element(ram+'PostalTradeAddress');later={'URIUniversalCommunication','SpecifiedTaxRegistration'};idx=next((i for i,n in enumerate(buyer) if n.tag.rsplit('}',1)[-1] in later),len(buyer));buyer.insert(idx,address);changed=True
  country=address.find(ram+'CountryID');subdivision=address.find(ram+'CountrySubDivisionName')
  if country is None:
   country=ET.Element(ram+'CountryID');country.text='DE';address.insert(list(address).index(subdivision) if subdivision is not None else len(address),country);changed=True
  elif subdivision is not None and list(address).index(country)>list(address).index(subdivision):
   address.remove(country);address.insert(list(address).index(subdivision),country);changed=True
 delivery=tx.find(ram+'ApplicableHeaderTradeDelivery')
 if 'delivery' not in skip and delivery is not None and delivery.find(ram+'ActualDeliverySupplyChainEvent') is None:
  event=ET.Element(ram+'ActualDeliverySupplyChainEvent');date=ET.SubElement(event,ram+'OccurrenceDateTime');ET.SubElement(date,udt+'DateTimeString',{'format':'102'}).text='20261201'
  anchor=delivery.find(ram+'DespatchAdviceReferencedDocument');delivery.insert(list(delivery).index(anchor) if anchor is not None else len(delivery),event);changed=True
 if 'terms' not in skip and settlement is not None and settlement.find(ram+'SpecifiedTradePaymentTerms') is None:
  terms=ET.Element(ram+'SpecifiedTradePaymentTerms');ET.SubElement(terms,ram+'Description').text='Payment due within 30 days'
  anchor=settlement.find(ram+'SpecifiedTradeSettlementHeaderMonetarySummation');settlement.insert(list(settlement).index(anchor) if anchor is not None else len(settlement),terms);changed=True
 if changed:path.write_bytes(ET.tostring(doc,encoding='utf-8',xml_declaration=True))
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
seed=root/'positive.xml';before=sha(seed);repair(seed);after=sha(seed)
for manifest_path in [root/'manifest.json',*root.glob('*/manifest.json')]:
 manifest=json.loads(manifest_path.read_text());cases=manifest.get('cases',[]);folder=manifest_path.parent;positives={}
 for case in cases:
  if case.get('expectedRuleOutcome')=='success':positives.setdefault(case.get('expectedRule'),[]).append(presence(folder/case['path']))
 for case in cases:
  path=folder/case['path'];rule=case.get('expectedRule');negative=case.get('expectedRuleOutcome')=='error' or case.get('expectedValid') is False;skip=set()
  if negative:
   state=presence(path)
   skip.update(k for k in paths if not state[k] and any(p[k] for p in positives.get(rule,[])))
   if rule in ('BR-10','BR-11','BR-57'):skip.add('buyer')
   if rule in ('BR-12','BR-CO-10'):skip.add('line')
   if rule in ('BR-IC-11',):skip.add('delivery')
   if rule in ('BR-CO-25',):skip.add('terms')
  repair(path,skip)
  key='xmlSha256' if 'xmlSha256' in case else 'sha256'
  if key in case:case[key]=sha(path)
  if case.get('seedSha256')==before:case['seedSha256']=after
 manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
