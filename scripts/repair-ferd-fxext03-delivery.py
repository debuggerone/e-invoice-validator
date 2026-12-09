#!/usr/bin/env python3
"""Keep the active EXTENDED registration-rule party schema-compatible."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';folder=Path('tests/Conformance/generated/zugferd-extended/rule-complex');path=folder/'manifest.json';data=json.loads(path.read_text())
for case in data['cases']:
 if case.get('expectedRule')!='BR-FXEXT-03' or case.get('expectedRuleOutcome') not in ('success','error'):continue
 file=folder/case['path'];raw=file.read_bytes()
 if hashlib.sha256(raw).hexdigest()!=case['sha256']:raise ValueError('Witness hash mismatch')
 doc=ET.fromstring(raw);delivery=doc.find('.//'+ram+'ApplicableHeaderTradeDelivery');party=delivery.find(ram+'ShipToTradeParty')
 if party is None:continue
 if party.find(ram+'Name') is None:name=ET.Element(ram+'Name');name.text='Example ship-to';party.insert(0,name)
 event=delivery.find(ram+'ActualDeliverySupplyChainEvent')
 if event is not None and list(delivery).index(party)>list(delivery).index(event):delivery.remove(party);delivery.insert(list(delivery).index(event),party)
 raw=ET.tostring(doc,encoding='utf-8',xml_declaration=True);file.write_bytes(raw);case['sha256']=hashlib.sha256(raw).hexdigest();case.pop('expectedStage',None);case.pop('schemaStageEvidence',None)
path.write_text(json.dumps(data,indent=2)+'\n')
