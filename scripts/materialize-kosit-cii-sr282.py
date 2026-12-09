#!/usr/bin/env python3
"""Bind XRechnung CII-SR-282 witnesses to KoSIT's actual pinned XSL.

The independently distributed CEN source has a different predicate. This
materializer changes only the three KoSIT scenarios and executes no rules.
"""
import copy, hashlib, json
from pathlib import Path
from xml.etree import ElementTree as ET

ROOT=Path('docs/validation/inventories')
RAM='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
RSM='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
XSL='{http://www.w3.org/1999/XSL/Transform}'
SVRL='{http://purl.oclc.org/dsdl/svrl}'
SHA=lambda b:hashlib.sha256(b).hexdigest()

def apply(data):
 binding=json.loads((ROOT/'xrechnung-cii-source-runtime-2026-08-31.json').read_text())
 asset=binding['cen_bundled_runtime']; path=Path('var/kosit-witness-source/config')/asset['path']; raw=path.read_bytes()
 if SHA(raw)!=asset['sha256']:raise ValueError('KoSIT runtime SHA mismatch')
 runtime=ET.fromstring(raw); assertions=[e for e in runtime.iter(SVRL+'failed-assert') if e.get('id')=='CII-SR-282']
 if len(assertions)!=1 or assertions[0].get('flag')!='warning' or assertions[0].find(XSL+'attribute').text!='not(ram:BuyerTaxRepresentativeTradeParty)':raise ValueError('Unexpected KoSIT runtime assertion')
 out=Path('tests/Conformance/generated/kosit-cii-sr282/xml');out.mkdir(parents=True,exist_ok=True); count=0
 for group in data['profiles']:
  if group.get('inventory_profile')!='xrechnung-cii':continue
  row=next(r for r in group['rules'] if r['id']=='CII-SR-282');ref=row['positive'];raw=Path(ref['path']).read_bytes()
  if SHA(raw)!=ref['sha256']:raise ValueError('Positive witness SHA mismatch')
  positive=ET.fromstring(raw);negative=copy.deepcopy(positive)
  agreement=negative.find(RSM+'SupplyChainTradeTransaction/'+RAM+'ApplicableHeaderTradeAgreement')
  if agreement is None or agreement.find(RAM+'BuyerTaxRepresentativeTradeParty') is not None:raise ValueError('Unexpected agreement context')
  party=ET.Element(RAM+'BuyerTaxRepresentativeTradeParty');ET.SubElement(party,RAM+'Name').text='Example buyer tax representative'
  # The D16B sequence places this directly before SellerTaxRepresentativeTradeParty,
  # or before the next subsequent member if the seller representative is absent.
  after={'SellerTaxRepresentativeTradeParty','ProductEndUserTradeParty','ApplicableTradeDeliveryTerms','BuyerOrderReferencedDocument','SellerOrderReferencedDocument','QuotationReferencedDocument','OrderResponseReferencedDocument','ContractReferencedDocument','DemandForecastReferencedDocument','SupplyInstructionReferencedDocument','PromotionalDealReferencedDocument','PriceListReferencedDocument','AdditionalReferencedDocument','RequisitionerReferencedDocument','BuyerAgentTradeParty','PurchaseConditionsReferencedDocument','SpecifiedProcuringProject','UltimateCustomerOrderReferencedDocument'}
  position=next((i for i,n in enumerate(agreement) if n.tag.startswith(RAM) and n.tag[len(RAM):] in after),len(agreement));agreement.insert(position,party)
  content=ET.tostring(negative,encoding='utf-8',xml_declaration=True);digest=SHA(content);target=out/(digest+'.xml');target.write_bytes(content)
  row.update(source_path=asset['path'],source_sha256=asset['sha256'],context_sha256=SHA(b'/rsm:CrossIndustryInvoice/rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeAgreement'),predicate_sha256=SHA(b'not(ram:BuyerTaxRepresentativeTradeParty)'),negative={'path':str(target),'sha256':digest,'severity':'warning','expected_stage':'schematron'},qualification='KoSIT 2026-08-31 bundled CII runtime assertion; buyer representative is inserted in D16B schema order. Runtime/source difference is intentional; independent replay remains required.')
  count+=1
 if count!=3:raise ValueError('Expected exactly three KoSIT CII scenarios')
 return data

if __name__=='__main__':
 path=ROOT/'cii-structural-static-candidates.json';data=apply(json.loads(path.read_text()));path.write_text(json.dumps(data,indent=2)+'\n')
