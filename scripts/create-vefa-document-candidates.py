#!/usr/bin/env python3
"""Materialize full-document candidates adapting declared CEN VEFA rule examples.

This generator does not validate any document. The seeds and outcomes require replay.
"""
import hashlib,json,zipfile,copy
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
z=zipfile.ZipFile('var/upstream/cen/source.zip');root=z.namelist()[0]
profiles=[('en16931-ubl-invoice','tests/Conformance/generated/en16931-ubl-invoice/baseline.xml','Invoice-unit-UBL/BR-CO-15.xml','BR-CO-15',1,5),('en16931-ubl-creditnote','tests/Conformance/generated/en16931-ubl-creditnote/baseline.xml','CreditNote-unit-UBL/BR-CO-15.xml','BR-CO-15',1,5),('en16931-cii','tests/fixtures/en16931-cii/reference-candidate.xml','cii/BR-CO-17.xml','BR-CO-17',1,4)]
cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}';ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}';rsm='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}'
for profile,seed,source,rule,positive,negative in profiles:
 data=Path(seed).read_bytes();source_path='test/'+source;source_data=z.read(root+source_path);base=ET.fromstring(data);dest=Path('tests/Conformance/generated')/profile/'vefa-adapted';dest.mkdir(parents=True,exist_ok=True); cases=[]
 for outcome,ordinal in [('success',positive),('error',negative)]:
  doc=copy.deepcopy(base)
  if outcome=='error':
   if profile.endswith('cii'):
    node=doc.find(f'./{rsm}SupplyChainTradeTransaction/{ram}ApplicableHeaderTradeSettlement/{ram}ApplicableTradeTax/{ram}CalculatedAmount');node.text='20.01'
   else:
    node=doc.find(f'./{cac}LegalMonetaryTotal/{cbc}TaxInclusiveAmount');node.text='782180.43'
  payload=ET.tostring(doc,encoding='utf-8',xml_declaration=True);path=dest/f'{rule}-{outcome}.xml';path.write_bytes(payload)
  cases.append({'path':path.name,'sha256':sha(payload),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':'fatal' if outcome=='error' else None,'expectedDocumentValidity':None,'verified':False,'upstreamSourcePath':source_path,'upstreamSourceSha256':sha(source_data),'upstreamTestOrdinal':ordinal,'seed':seed,'seedSha256':sha(data),'adaptation':'Uses the complete local unverified baseline and equivalent arithmetic relation, not the original snippet values. The negative changes only the relevant total/tax amount; overlapping failures may occur.'})
 (dest/'manifest.json').write_text(json.dumps({'profile':profile,'sourceCommit':'d0dea7300c2ad60d50af4a4f31e122fdbf7c0ed3','status':'unverified','cases':cases},indent=2)+'\n')
