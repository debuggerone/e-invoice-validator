#!/usr/bin/env python3
"""Author unverified EXTENDED 205 conflict witnesses; no upstream examples used."""
import hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
base=Path('tests/Conformance/generated/zugferd-extended');seed=base/'positive.xml';out=base/'datetime-205-conflict';out.mkdir(parents=True,exist_ok=True)
rsm='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}';ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';udt='{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}'
proof=json.loads(Path('docs/validation/inventories/zugferd-extended-datetime-205-source-conflict.json').read_text());source=seed.read_bytes();cases=[]
for outcome,value in (('source-positive','202601011200'),('source-negative','20260101120000')):
 doc=ET.fromstring(source);issue=doc.find(rsm+'ExchangedDocument/'+ram+'IssueDateTime/'+udt+'DateTimeString')
 if issue is None or issue.get('format')!='102':raise ValueError('Seed must preserve a valid format-102 issue date')
 delivery=doc.find(rsm+'SupplyChainTradeTransaction/'+ram+'ApplicableHeaderTradeDelivery')
 if delivery is None:raise ValueError('Missing delivery context')
 event=delivery.find(ram+'ActualDeliverySupplyChainEvent')
 if event is None:event=ET.SubElement(delivery,ram+'ActualDeliverySupplyChainEvent')
 date=event.find(ram+'OccurrenceDateTime')
 if date is None:date=ET.SubElement(event,ram+'OccurrenceDateTime')
 timestamp=date.find(udt+'DateTimeString')
 if timestamp is None:timestamp=ET.SubElement(date,udt+'DateTimeString')
 timestamp.set('format','205');timestamp.text=value
 content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path=out/(outcome+'.xml');path.write_bytes(content)
 cases.append({'path':path.name,'sha256':hashlib.sha256(content).hexdigest(),'expectedSourceRule':'BR-FXEXT-CII-DT-097a','expectedSourceRuleOutcome':'success' if outcome=='source-positive' else 'error','expectedConflictingRule':'FX-SCH-A-000786','expectedPipelineValid':False,'verified':False})
(out/'manifest.json').write_text(json.dumps({'profile':'zugferd-extended','sourceSha256':proof['runtime_sha256'],'seed':str(seed),'seedSha256':hashlib.sha256(source).hexdigest(),'qualification':'Project-authored conflict candidates, not yet validated; expected FX-SCH-A-000786 is retained and both source assertion outcomes require original SVRL runtime replay.','cases':cases},indent=2)+'\n')
