#!/usr/bin/env python3
"""Complete project-owned FeRD positive party contexts, retaining negatives."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
base=Path('tests/Conformance/generated')
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
party_names={'BuyerAgentTradeParty','BuyerTaxRepresentativeTradeParty','ProductEndUserTradeParty','SalesAgentTradeParty','SellerTaxRepresentativeTradeParty','PayeeTradeParty','InvoiceeTradeParty','InvoicerTradeParty','PayerTradeParty','ShipToTradeParty','UltimateShipToTradeParty','ShipFromTradeParty','ItemSellerTradeParty','ManufacturerTradeParty'}
for profile in ('zugferd-basic-wl','zugferd-basic','zugferd-comfort','zugferd-extended'):
 folder=base/profile
 for manifest_path in [folder/'manifest.json',*folder.glob('*/manifest.json')]:
  manifest=json.loads(manifest_path.read_text());cases=manifest.get('cases',[]);changed=False
  negatives={c['path'] for c in cases if c.get('expectedRuleOutcome')=='error' or c.get('expectedValid') is False}
  for case in cases:
   if case['path'] in negatives or not (case.get('expectedRuleOutcome')=='success' or case.get('expectedValid') is True):continue
   path=manifest_path.parent/case['path'];doc=ET.parse(path).getroot();modified=False
   for party in doc.iter():
    name=party.tag.rsplit('}',1)[-1]
    if name not in party_names:continue
    if party.find(ram+'Name') is None:
     node=ET.Element(ram+'Name');node.text='Example '+name;before={'RoleCode','Description','SpecifiedLegalOrganization','PostalTradeAddress','URIUniversalCommunication','SpecifiedTaxRegistration','DefinedTradeContact'}
     index=next((i for i,n in enumerate(party) if n.tag.rsplit('}',1)[-1] in before),len(party));party.insert(index,node);modified=True
    # Name precedes RoleCode in D16B; older generated positives had the reverse order.
    role=party.find(ram+'RoleCode');party_name=party.find(ram+'Name')
    if role is not None and party_name is not None and list(party).index(party_name)>list(party).index(role):party.remove(party_name);party.insert(list(party).index(role),party_name);modified=True
    if profile=='zugferd-extended':
     for identifier in party.findall('./'+ram+'SpecifiedTaxRegistration/'+ram+'ID'):
      if identifier.get('schemeID')!='VA':identifier.set('schemeID','VA');modified=True
    if name in ('SellerTaxRepresentativeTradeParty','BuyerTaxRepresentativeTradeParty'):
     if name=='SellerTaxRepresentativeTradeParty' and party.find(ram+'PostalTradeAddress') is None:
      address=ET.Element(ram+'PostalTradeAddress');ET.SubElement(address,ram+'CountryID').text='DE';before={'URIUniversalCommunication','SpecifiedTaxRegistration'};index=next((i for i,n in enumerate(party) if n.tag.rsplit('}',1)[-1] in before),len(party));party.insert(index,address);modified=True
     if party.find(ram+'SpecifiedTaxRegistration') is None:
      tax=ET.SubElement(party,ram+'SpecifiedTaxRegistration');ET.SubElement(tax,ram+'ID',{'schemeID':'VA'}).text='DE123456789';modified=True
   if not modified:continue
   data=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path.write_bytes(data);digest=hashlib.sha256(data).hexdigest()
   for same in cases:
    if same.get('path')==case['path']:
     key='xmlSha256' if 'xmlSha256' in same else 'sha256'
     if key in same:same[key]=digest
   changed=True
  if changed:manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')
