#!/usr/bin/env python3
"""Record observed pinned FeRD calendar limits and separate format negatives."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET
root=Path('tests/Conformance/generated');rsm='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}';ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';udt='{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}'
report=json.loads(Path('var/ci/fourth/zugferd-candidates/zugferd-candidate-results.json').read_text())
labels={'minimum':'MINIMUM','basic-wl':'BASIC WL','basic':'BASIC','comfort':'EN16931'}
for profile,label in labels.items():
 folder=root/('zugferd-'+profile);path=folder/'manifest.json';manifest=json.loads(path.read_text());case=next(x for x in manifest['cases'] if x['path']=='invalid-date.xml')
 evidence=next(x for x in report if x['profile']==label and x['fixture']=='invalid-date.xml')
 source=json.loads(next(Path('docs/validation/inventories').glob('zugferd-'+profile+'-source-runtime-*.json')).read_text())
 if not evidence['actualComplete'] or not evidence['actualValid']:raise ValueError('Recorded release behavior differs for '+profile)
 case['expectedValid']=True;case['expectedRule']=None
 case['qualification']='Pinned FeRD 2.5.2 release limitation: this impossible calendar value was accepted, not asserted to be a valid calendar date. Separate invalid-format candidate checks BR-03.'
 case['observation']={'run':'48255831671','inputSha256':evidence['sha256'],'runtimeSha256':source['runtime_asset']['sha256'],'complete':True,'validAccordingToPinnedRules':True}
 seed=ET.parse(folder/'positive.xml').getroot();date=seed.find(rsm+'ExchangedDocument/'+ram+'IssueDateTime/'+udt+'DateTimeString');date.text='20261201';date.set('format','999')
 data=ET.tostring(seed,encoding='utf-8',xml_declaration=True);name='invalid-date-format.xml';(folder/name).write_bytes(data)
 new={'path':name,'expectedValid':False,'expectedRule':'BR-03','expectedSeverity':'error','xmlSha256':hashlib.sha256(data).hexdigest(),'sourceRuntimeSha256':source['runtime_asset']['sha256'],'verified':False,'qualification':'Valid calendar text with non-102 format targets the pinned published BR-03; CI must verify the rule and severity.'}
 manifest['cases']=[x for x in manifest['cases'] if x['path']!=name]+[new];path.write_text(json.dumps(manifest,indent=2)+'\n')
